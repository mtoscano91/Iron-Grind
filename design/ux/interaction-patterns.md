# Interaction Pattern Library: Iron Grind

> **Status**: Draft
> **Author**: ux-designer
> **Last Updated**: 2026-11-30 (Action Bar, from `design/ux/action-bar.md`: Skill Slot becomes the **Action Slot** — holds a skill, a potion item or nothing; potion tier chip + stock badge; shared effect-type cooldown; empty-tap hint; cooldown tap ignored with a once-per-cooldown chat line; Long-Press Context Menu **icon-grid variant** (select, then a second tap binds); catalog rows updated). Previous: 2026-11-27 (Party Chat Panel, from `design/ux/party-chat-panel.md` OQ-PCP-11: Chat Preview Lines added; Persistent Chat Panel own-line states, local lines, "New ↓" chip, 50-message history; Compose Button narrow variant; Input Field with Validation limit / paste / trim rules; Character Counter near-limit state and Send enabled at exactly the limit; Keyboard-Slide Layout Shift split variant. Earlier: Timed Prompt Banner added, from `design/ux/invite-banner.md`. Earlier: Party Panel `/ux-review`: Confirm Button with Spinner inline timeout variant; Party Member Row mark wraps under the HP bar. Earlier: Party Panel, from `design/ux/party-panel.md`: Party Member Row and Player Card added; Party Frame entry corrected (96 × 46 dp, cap 4, taps = friendly targeting, leader crown + XP-ineligible mark); Status Countdown Panel inline header variant. Earlier: Death Overlay, from `design/ux/death-overlay.md`: Status Countdown Panel and Over-HUD Notice Card added. Earlier: NPC Shop `/ux-review`: Item Row two-line variant; Destructive Confirmation Overlay confirm-button style rule; Item Slot 64pt size needs safe height ≥ 372pt. Earlier: NPC Shop, from `design/ux/npc-shop.md`: Quantity Selector hold-to-repeat and "1 / All" shortcut variant; Item Slot "unavailable for this screen" state and NPC Shop in "Used In"). Same day, earlier (Enhancement, from `design/ux/enhancement-screen.md`: First-Use Rules Card added; Item Slot strip variant and level badge colour bands; Stat Delta Row inline before → after variant; Outcome Animation gold success / Primary Text labels / screen-wide destruction; Confirm Button with Spinner timeout exception; Destructive Confirmation Overlay for Enhancement only at ≥ 35%). Same day, earlier — Inventory: Item Slot, Stat Delta Row, Target-Pick Banner added and a compact Resource Bar variant, from `design/ux/inventory-screen.md`; Inventory added to "Used In" of reused patterns; Inventory Grid and Equipment Slot Display gaps closed). Same day, earlier: 5 patterns added from `design/ux/login-registration.md`; Login / Auth Screen and Character Select gaps closed. Previous: 2026-06-27
> **Version**: 1.0
> **Engine**: Unity 6.3 LTS
> **UI Framework**: UI Toolkit (UIDocument / VisualElement / UXML / USS) per ADR-005
> **Related Documents**:
> - `design/art/art-bible.md` — visual standards (colors, typography, iconography)
> - `design/accessibility-requirements.md` — Standard tier commitments
> - `design/ux/hud.md` — HUD screen spec (references patterns throughout)
> - `docs/architecture/ADR-005-hud-ui-framework-ui-toolkit.md` — UI framework constraints
> - `docs/architecture/ADR-008-combat-ui-framework.md` — Combat UI constraints

> **Why this document exists**: Every screen spec can say "uses Skill Slot pattern"
> rather than re-specifying tap behavior, cooldown overlay, long-press threshold, and
> rejection shake from scratch. This library is the single source of truth for all
> reusable interaction behaviors across Iron Grind. Programmers implement from here;
> designers reference here before inventing new interactions.
>
> **When to update**: Add a row to the catalog index and a new pattern entry whenever
> a `/ux-design` session introduces an interaction not already listed. Never design an
> interaction without checking here first.
>
> **Status definitions**:
> - **Draft**: Specified but not yet implemented or validated
> - **Stable**: Implemented, tested, and validated in at least one shipped screen
> - **Deprecated**: Being phased out — do not use in new screens

---

## How to Use This Library

**Designing a screen**: Browse the Pattern Catalog Index before inventing new
interactions. Reference patterns by name in screen specs (e.g., "uses Quantity
Selector pattern"). If no pattern fits, propose a new entry here before writing
the screen spec.

**Implementing a screen**: When a spec says "use [PatternName] pattern," find it here
for the complete specification, Unity-specific implementation notes, and accessibility
requirements. The spec cannot override a pattern's accessibility requirements.

**Reviewing a screen spec**: All interactive elements must reference a pattern by name
or include their own full interaction specification. "Standard button" is not valid.

**Updating a pattern**: Changes to a Stable pattern affect every screen that uses it.
Audit all usages (search screen specs for the pattern name), get ux-designer approval,
and update this document simultaneously with any implementation change.

---

## Pattern Catalog Index

| Pattern Name | Category | One-Line Description | Used In | Status |
|---|---|---|---|---|
| Resource Bar | Data Display | Linear fill bar for HP, MP, XP, or charge — with numeric value and threshold states; compact variant (4pt) for menu headers | HUD, Inventory (compact) | Draft |
| Touch Toggle | Input | Binary on/off button that retains state between sessions | HUD (auto-attack, auto-run), Inventory (sort) | Draft |
| Expand/Collapse | Input | Single-tap toggle that reveals or hides a secondary content region with an animated slide + fade | HUD, Combat UI (skill bar) | Draft |
| Skill Slot → **Action Slot** | Combat UI | Tap-to-activate slot holding a skill, a potion item or nothing, with cooldown arc overlay, potion tier chip + stock badge, and long-press binding | Combat UI / Action Bar | Draft |
| Cooldown Arc | Combat UI | Radial arc + countdown number that depletes over a skill's cooldown duration | Combat UI | Draft |
| Long-Press Context Menu | Gesture | Hold ≥ 500ms to open a bottom-anchored option sheet; drag cancels; icon-grid variant anchored to the pressed slot | Combat UI / Action Bar (slot binding), Inventory (bar editor) | Draft |
| Toast Notification | Feedback | Non-blocking temporary message that auto-dismisses after a fixed duration | Combat UI, HUD (loot), Inventory, Party Panel | Draft |
| Shake Feedback | Feedback | Brief horizontal oscillation applied to a UI element to signal a rejected or blocked action | Combat UI (skill rejection) | Draft |
| Status Effect Icon | Data Display | Small icon displaying an active buff or debuff with optional stack count; tray scrolls when count exceeds max visible | HUD | Draft |
| Party Frame | Data Display | Compact pill showing one party member's role, name, HP fill, status, leader crown and XP-ineligible mark; tap = friendly target | HUD | Draft |
| Party Member Row | Data Display | Two-line roster row: role, name, level, crown, then HP bar or status words, plus an XP-ineligible mark; display only | Party Panel | Draft |
| Player Card | Input | Small card in the target-frame slot after tapping another player in the world: name, level, one action (Invite) | HUD (Party Panel spec) | Draft |
| Target Frame | Data Display | Enemy name + level + HP bar shown while a hostile target is selected; tap anywhere on frame to dismiss | HUD | Draft |
| Loot Countdown Notification | Feedback | Item assignment toast with a shrinking pie-timer indicating pickup expiry | HUD | Draft |
| Context-Adaptive Overlay | Feedback | A panel background that dims during active gameplay and restores on new content or tap | HUD (chat panel) | Draft |
| Safe Area Container | Layout | Root element that applies `Screen.safeArea` insets before any child layout is computed | HUD, Combat UI, all screens (incl. Login, Inventory) | Draft |
| Tabbed Panel | Navigation | Two-tab switcher within a single modal screen | NPC Shop (Buy / Sell) | Draft |
| Scrollable Item List | Layout | Vertically scrollable list with optional section headers | NPC Shop | Draft |
| Item Row | Data Display | Single row in a list or grid showing item icon, name, and a numeric value (price or sell value) | NPC Shop (Inventory uses Item Slot instead) | Draft |
| Quantity Selector | Input | Integer stepper (− / value / +) with live total preview, hold-to-repeat, optional "1 / All" shortcuts | NPC Shop, Inventory (discard) | Draft |
| Confirm Button with Spinner | Input | CTA button that disables and shows a spinner immediately on tap, re-enables only on server response | NPC Shop, Enhancement, Login, Inventory, Party Panel | Draft |
| Locked Item State | Data Display | Greyed-out item slot with a lock icon — visible but non-interactive; communicates deliberate protection | NPC Shop (Sell tab), Inventory | Draft |
| Destructive Confirmation Overlay | Modal | Full-screen blocking overlay requiring explicit secondary confirm before an irreversible server action | NPC Shop (scroll purchase), Enhancement, Login (class), Inventory (discard, merge), Party Panel (Leave, Disband) | Draft |
| Risk Warning Badge | Feedback | Colored border + warning icon applied to a UI element when a high-risk outcome probability exceeds a threshold | Enhancement | Draft |
| Outcome Animation | Feedback | Distinct VFX + label sequence communicating a binary irreversible outcome (success burst vs. destruction crack) | Enhancement | Draft |
| Persistent Chat Panel | Layout | Always-visible scrollable message history with passive read surface and dedicated compose trigger; own-line states (Sending / Failed), local lines, "New ↓" chip | Party Chat Panel (wide layout, typing history column) | Draft |
| Chat Preview Lines | Feedback | Newest 3 messages as touch-through strips that fade after 8 s; replaces the panel where there is no room for it | Party Chat Panel (narrow layout) | Draft |
| Compose Button | Input | Dedicated 44pt button at the edge of the chat panel (or alone in the corridor on narrow screens) that opens the keyboard; the panel itself does not open the keyboard on tap | Party Chat Panel | Draft |
| Input Field with Validation | Input | Text input that enforces byte/codepoint limits; send action disabled when field is empty; input stops at the limit | Party Chat Panel, Party Panel (name) | Draft |
| Character Counter | Feedback | Live X/N counter inside or below an input field; amber near the limit, red at it (send stays enabled at exactly the limit) | Party Chat Panel | Draft |
| Keyboard-Slide Layout Shift | Layout | Panel or screen region that animates upward in sync with the iOS soft keyboard animation when the keyboard raises; split variant (history left, input row center) | Party Chat Panel | Draft |
| Password Field | Input | Masked input with a 44pt show/hide toggle; never trimmed, logged or stored | Login / Registration | Draft |
| Form Banner | Feedback | One-line form result strip (error / info); no auto-dismiss; clears on edit or new submit | Login / Registration | Draft |
| Inline Field Error | Feedback | Short error under a field + red border, shown on focus loss or server answer | Login / Registration, Inventory (requirement line styling) | Draft |
| Selectable Card | Input | Large single-choice card; check mark + border when selected; no preselection for permanent choices | Login / Registration (class) | Draft |
| Blocking Progress Overlay | Modal | Dimming overlay with spinner, phase status line, optional retry line and Cancel | Login / Registration (Connecting) | Draft |
| Item Slot | Data Display / Input | Square grid cell for one item: icon, tier border, quantity and `+N` badges, lock, selection ring; tap selects, optional long-press | Inventory (bag + gear), Enhancement (picker strip), NPC Shop (Sell tab); Loot discard modal (planned) | Draft |
| Stat Delta Row | Data Display | One stat: value plus ▲ / ▼ / = signed change against a reference item; inline before → after variant | Inventory (item card), Enhancement (gains line) | Draft |
| First-Use Rules Card | Modal | One-time card before a screen stating a rule the player must know before acting; "I understand"; never shown again for that character | Enhancement | Draft |
| Target-Pick Banner | Input | Temporary mode strip ("Tap a slot to …" + Cancel): the next tap on a target completes the action | Inventory (Move) | Draft |
| Status Countdown Panel | Feedback | Non-interactive panel with a server-ended countdown; shows a gap text instead of 0 until the server confirms; inline header variant | Death Overlay, Party Panel (inline) | Draft |
| Over-HUD Notice Card | Modal | One-time card over the HUD for something that happened off-screen; OK; waits for HUD top + town; queued oldest first | Enhancement (Late / missed result), Death Overlay (ghost death) | Draft |

---

## Patterns

---

### Resource Bar

**Category**: Data Display
**Used In**: HUD (HP bar, MP bar, XP bar, auto-attack charge bar), Inventory (compact variant — header HP/MP strip)
**Status**: Draft

**Description**: A horizontal fill bar representing a bounded continuous value. Always
accompanied by a numeric or percentage readout for colorblind-safe communication.
Threshold states (critical, full) apply visual treatments beyond color alone.

**Specification**:
- Fill value is `currentValue / maxValue` clamped to [0, 1]
- Numeric label displays `floor(currentValue)` or a percentage — never hidden
- **Critical threshold** (HP only): at `currentValue / maxValue < 0.2`, apply: red
  tint, pulsing border, skull icon. The border pulse is the non-color indicator;
  the red tint is secondary
- **Full state**: no special treatment — full bars are the neutral/positive state
- Fill updates smoothly (lerp at 10 units/sec, or instantly at zone entry) — never
  snaps except on zone load
- Bar itself is non-interactive (`PickingMode.Ignore` in UI Toolkit)
- Touch target: none — this is a display element. If the bar is also a tap target
  (e.g., target frame HP bar to dismiss), the tap target is a separate transparent
  overlay element

**Accessibility**:
- Numeric value always shown — color alone never communicates the fill state
- Critical threshold uses a shape change (skull icon) in addition to color
- Minimum bar height: 8dp (legible at arm's length on iPhone SE)
- Colorblind modes: do not shift the base bar color; shift the critical-state tint

**Compact variant** (added 2026-11-27, Inventory header): 4pt-tall bar with its numeric value beside it, for full-screen menus that keep the player aware of combat. The 8dp minimum does not apply because the number, not the bar, carries the value; the critical skull icon is still shown next to the number. Not for the HUD itself.

**When to Use**: Any bounded resource that the player must monitor in real time
(HP, MP, XP, charge progress).

**When NOT to Use**: Discrete counts (skill charges, stack counts) — use a numeric
label or pip display instead. Non-real-time progress (quest progress, achievement
progress) — use a progress indicator in the relevant screen, not the HUD.

---

### Touch Toggle

**Category**: Input
**Used In**: HUD (auto-attack toggle, auto-run toggle), Inventory (sort: Slot order / By type)
**Status**: Draft

**Description**: A binary on/off button that communicates its current state through
visual weight and icon change — not color alone. State persists across zone transitions
and is server-authoritative (the server does not act on the toggle; the client uses
it to decide whether to send inputs).

**Specification**:
- Two visual states: **Active** (filled background, solid icon) and **Inactive**
  (outline background, desaturated icon)
- On tap: state flips immediately (optimistic local update); no network round-trip
- Tap target: minimum 44×44dp
- No hold behavior — this is a single tap action
- Icon must communicate state without relying on color alone: use filled vs. outline
  icon variant (e.g., filled sword = auto-attack on; outline sword = off)
- State is read by the client each tick; it does not disable the underlying system —
  it stops the client from sending inputs to that system

**Accessibility**:
- Accessible name must be dynamic: "Auto-attack: On" / "Auto-attack: Off"
- State change produces a brief tactile response (iOS haptic feedback, if enabled)
- Tap target is 44×44dp regardless of visual icon size

**When to Use**: Persistent on/off preferences that the player switches infrequently
during active play.

**When NOT to Use**: Actions with a discrete outcome per press (casting a skill,
buying an item). Those use Confirm Button or Skill Slot.

---

### Expand/Collapse

**Category**: Input
**Used In**: HUD, Combat UI (skill bar expand/collapse via +/− button)
**Status**: Draft

**Description**: A single-tap toggle that reveals or hides a secondary content region
using an animated slide + fade (amended 2026-11-30; was a height transition). The primary content region does not move. The
toggle button icon updates to reflect the current state (+/−).

**Specification**:
- On tap: ~~the secondary region transitions from `height: 0` to its full height (or
  vice versa) using USS `transition: height 200ms ease-in-out`~~ *(amended 2026-11-30,
  `combat-ui.md` CR-CUI-8 / `design/ux/action-bar.md`)* the secondary region slides
  up 8dp and fades in (`opacity` + `translate`, 160ms ease-out); collapse fades and
  slides down (100ms linear), then `display: None`. Reduce Motion: fade only
- The primary region is anchored — it must not shift on expand or collapse
- Toggle icon: `+` when collapsed (secondary hidden), `−` when expanded (secondary
  visible)
- Tap target: minimum 44×44dp on the toggle button
- State persistence: the expanded/collapsed state is server-persisted (1-bit flag in
  `SkillBarLayout`); restored on zone entry
- No drag gesture — expand/collapse is tap-only; a drag on the toggle button is
  treated as a scroll, not an expand action

**Accessibility**:
- Accessible role: toggle button
- Accessible state: "expanded" / "collapsed"
- Transition respects Reduce Motion: if enabled, skip the height animation (instant
  show/hide)

**When to Use**: Secondary content that is relevant only some of the time and would
clutter the primary layout if always visible (skill bar second row, filter panels).

**When NOT to Use**: Content that changes the underlying data or performs an action —
that is a Confirm Button, not an expand toggle. Do not use for navigation (tabs belong
to Tabbed Panel).

---

### Skill Slot

**Category**: Combat UI
**Used In**: Combat UI (S1–S8)
**Status**: Draft

**Description**: A 52×52dp touch target that activates an ability on tap. Displays
the bound skill's icon, a cooldown arc overlay when the skill is on cooldown, and a
lock/disabled mask when the skill cannot be cast. Long-press (≥ 500ms without drag)
opens the binding context menu.

**Specification**:
- **Visual states**:
  - *Ready*: full-opacity icon, no overlay, interactive
  - *Cooldown*: icon dimmed to 50%, cooldown arc overlay active, countdown number visible, non-interactive
  - *Disabled (no mana)*: icon dimmed, MP-insufficient indicator (see Shake Feedback), immediately interactive again after feedback
  - *No skill bound*: empty slot background, no icon, non-interactive for casting but interactive for binding
  - *Locked (class gate)*: greyed icon, lock icon overlay, non-interactive
- **Tap behavior**: client pre-checks before sending `SkillCastRequest` — if cooldown active or no target selected, do not send; show appropriate feedback (Shake or Toast)
- **Long-press threshold**: 500ms. If finger moves ≥ 8dp before 500ms elapses, cancel long-press (treat as scroll/drag)
- **Slot size**: 52×52dp visual; 56×56dp tap target (4dp invisible extension on all sides)
- `PickingMode.Position` on the slot root; `PickingMode.Ignore` on all overlay elements (arc, lock icon, countdown)

**Accessibility**:
- Accessible name: "[Skill Name] — Ready" / "[Skill Name] — Cooldown: [N]s" / "Empty slot"
- Accessible role: button
- Slot tap target meets 44pt minimum (56dp tap area)

**When to Use**: Any activatable ability mapped to a persistent slot.

**When NOT to Use**: Inventory items, consumables (use Item Row or a dedicated consumable pattern), or settings toggles (use Touch Toggle).

**Action Slot extension** *(added 2026-11-30, `design/ux/action-bar.md` — supersedes "consumables" in When NOT to Use above)*: the same 52dp slot holds a skill, **one exact potion item**, or nothing.
- *Potion content*: icon + tier chip "S" / "M" / "L" top-left (14sp bold, one localized character) + stock badge bottom-right (14sp bold; bag total of the item; red at 1; "0" at none; "999+" cap). Out of stock: icon 30% + "0", binding kept; Out of stock + cooldown: arc over the 30% icon, no ready flash on expiry.
- *Shared cooldown*: every slot holding a potion of one effect type shows that type's arc and seconds together; the same skill or potion may sit in several slots.
- *Empty slot*: faint outline; a tap shows the toast "Hold to set this slot."
- *Cooldown tap*: ignored — no shake, no toast, no sound; a local line "{name} is on cooldown." in the party chat (2s toast when solo), once per cooldown. Other blocked taps keep Shake / Toast.
- *Long-press*: progress ring from 200ms, opens the Long-Press Context Menu icon-grid variant at 500ms; works on every slot, including while dead.
- Accessible names: "Slot 3, HP Potion Small, 12 left, ready" / "…, on cooldown, 14 seconds" / "Slot 7, empty, hold to set".

---

### Cooldown Arc

**Category**: Combat UI
**Used In**: Combat UI (overlaid on Skill Slot)
**Status**: Draft

**Description**: A radial arc rendered via Painter2D `generateVisualContent` callback
that depletes clockwise as a skill's cooldown elapses. A numeric countdown (whole
seconds) displays in the slot center. The arc interpolates at 60fps using
`Time.time`-based math — it does not step at the server tick rate.

**Specification**:
- **Arc origin**: `cooldownExpiryTick` (absolute server tick from `SkillCooldownUpdate`
  or `SkillCooldownSnapshot`)
- **Local time interpolation**: `fractionRemaining = (expiryTick − ServerTime.Tick) / totalCooldownTicks`, clamped [0, 1]; updated every frame via `Time.deltaTime` accumulation
- **Arc sweep**: starts at 12 o'clock, sweeps clockwise. Full arc (1.0) = skill just cast; empty arc (0.0) = skill ready
- **Countdown number**: `ceil(secondsRemaining)` displayed in slot center; hidden when `secondsRemaining < 0.5`
- **Arc disappearance**: arc is hidden and slot becomes interactive when `fractionRemaining ≤ 0`
- **Cold-start**: on zone entry before `SkillCooldownSnapshot` arrives, all slots show Ready. Snapshot arrives ~1–2s later; slots update to correct state

**Accessibility**:
- Non-color arc indicator: arc shape + countdown number together communicate cooldown state without color
- Arc tint must not be the sole differentiator — the number is the primary signal for colorblind players

**When to Use**: Only on Skill Slot elements that have a server-authoritative cooldown.

**When NOT to Use**: Client-only timers (loot countdown uses Loot Countdown Notification pattern instead). Non-skill timers.

**Implementation Note**: Painter2D arcs must be validated by the performance analyst
for ≤ 0.3ms at 8 simultaneous arcs on iPhone SE 3rd gen before the Combat UI
implementation sprint begins (CR-CUI-19 gate).

---

### Long-Press Context Menu

**Category**: Gesture / Input
**Used In**: Combat UI (skill slot binding)
**Status**: Draft

**Description**: A bottom-anchored option sheet that opens after the player holds a
target element for ≥ 500ms without moving the finger. If the finger travels ≥ 8dp
before the threshold elapses, the long-press is cancelled and no menu opens. Each
option in the sheet is a full-width tap target (minimum 44dp tall).

**Specification**:
- **Trigger**: pointer-down held ≥ 500ms with ≤ 8dp finger travel
- **Cancel condition**: pointer moves ≥ 8dp at any point before 500ms → no menu, treat as scroll or drag
- **Appearance**: sheet slides up from screen bottom (200ms ease-out); backdrop dims to 40% opacity
- **Dismiss**: tap outside the sheet, tap a backdrop, or tap a cancel option
- **Option height**: minimum 56dp per row (provides 44pt tap target with padding)
- **Option count**: no maximum, but sheets taller than 60% screen height should scroll internally
- **Accessibility**: each option must have an accessible name; the sheet itself must be announced as "context menu, [N] options"
- **No nested menus**: this pattern is always flat; hierarchical menus are out of scope

**Icon-grid variant** *(added 2026-11-30, `design/ux/action-bar.md` — the action bar binding menu)*: instead of a bottom sheet, a panel that opens upward from the top-centre of the pressed slot, clamped inside the safe area on all sides (fade + scale 0.96 → 1.0, 120ms; no backdrop dim, a transparent blocker catches outside taps). Title + one caption line; a grid of 52dp cells, 6 columns, 8dp gaps, in labelled sections; text buttons (44dp) in a bottom row. **Two-tap selection**: the first tap on a cell selects it (ring + caption shows its name and facts); a second tap on the same cell commits and closes. No scrolling: the content must fit (≈ 376 × 308dp on the iPhone SE); at +40% text the caption may wrap and the panel grows upward. Also opened from the Inventory bar editor (a tap on a slot, no hold).

**When to Use**: Secondary or configuration actions triggered from an element that has a primary tap action (skill slot cast → long-press to bind).

**When NOT to Use**: Destructive actions that require confirmation — those belong in Destructive Confirmation Overlay. Navigation actions — those belong in explicit buttons.

---

### Toast Notification

**Category**: Feedback
**Used In**: Combat UI (skill rejection), HUD (loot assignment — see Loot Countdown Notification for the timer variant), Inventory (request failures, "Assigned to … slot")
**Status**: Draft

**Description**: A non-blocking text message that appears near the triggering element
or at a fixed screen position and auto-dismisses after 2–3 seconds. The player does
not need to interact with it. Multiple toasts stack vertically; oldest dismiss first.

**Specification**:
- **Duration**: 2s default; 3s for messages requiring more reading time (> 20 characters)
- **Position**: near the element that triggered the toast, or fixed bottom-center for system messages
- **Stack behavior**: new toasts appear above existing ones; maximum 3 simultaneous toasts; oldest toast is dismissed early if a 4th arrives
- **Dismiss**: auto-dismiss only; no tap-to-dismiss (tap passes through to the game world)
- **Animation**: fade-in 150ms, hold, fade-out 200ms; no slide (Reduce Motion compatibility)
- **Content**: short label (≤ 32 characters); no icons required but supported

**Accessibility**:
- Duration minimum 2s (per Standard tier — no auto-dismiss in under 2s)
- Text must meet 4.5:1 contrast against the toast background
- Screen reader should announce the toast content on appearance

**When to Use**: Ephemeral feedback for rejections, confirmations, or status changes that do not require player action.

**When NOT to Use**: Outcomes that require player acknowledgement (use Destructive Confirmation Overlay or a modal). Timers or countdowns (use Loot Countdown Notification). Persistent status (use Status Effect Icon or a HUD element).

---

### Shake Feedback

**Category**: Feedback
**Used In**: ~~Combat UI (skill slot — blocked tap feedback)~~ Death overlay (bag button). *(Amended 2026-12-03, user decision at Combat UI Story 009 readiness: the dead auto-attack toggle shows the red outline instead.)* *(Amended 2026-12-02, user decision: action bar slots no longer shake; they use a 200 ms red outline in `--color-danger-alert` for everyone — the Reduce Motion variant below, made the default for slots. `design/ux/action-bar.md` Transitions & Animations.)*
**Status**: Draft

**Description**: A brief horizontal oscillation applied to a UI element to signal that
an action was attempted but rejected. Does not open any menu or require player input.
Communicates "this didn't work" without interrupting flow.

**Specification**:
- **Duration**: ~~300ms total~~ 180ms total, 3 oscillation cycles *(amended 2026-11-30, `design/ux/action-bar.md` ux-review — matches combat-ui.md Visual)*
- **Amplitude**: ~~6dp~~ ±4dp horizontal displacement
- **Trigger**: immediately on tap-down rejection (no network round-trip needed — client pre-check)
- **Concurrent shakes**: only the tapped element shakes; other elements are unaffected
- **Easing**: ease-in-out for natural feel

**Accessibility**:
- Reduce Motion: skip the shake; substitute a brief (200ms) red border flash instead
- The rejection must also be communicated via a Toast Notification — shake alone is not sufficient for screen readers

**When to Use**: Rejected or blocked tap actions where the element stays in place and the player should understand "try something else."

**When NOT to Use**: Destructive actions, network errors, or any situation where the player needs to read a message. Combine with Toast Notification for those cases.

---

### Status Effect Icon

**Category**: Data Display
**Used In**: HUD (buff/debuff tray)
**Status**: Draft

**Description**: A small icon (32×32dp) representing an active status effect, with an
optional stack count badge. Effects display in a horizontal tray; when the active count
exceeds the tray's visible capacity (6), scroll arrows appear.

**Specification**:
- **Icon size**: 32×32dp visual; non-interactive by default (PickingMode.Ignore)
- **Stack count badge**: displayed bottom-right of icon when stacks > 1; minimum 14pt font
- **Tray capacity**: 6 visible slots; scroll arrows appear at position 1 and 6 when count > 6; scroll arrows are 44×44dp tap targets
- **Color coding**: buff icons use a warm tint; debuff icons use a cool tint — but the icon shape is the primary differentiator (colorblind safety)
- **Duration indicator**: optional; if shown, use a Resource Bar arc or underline — not a countdown number (too small at 32dp)
- **Update trigger**: `OnBuffApplied` / `OnBuffExpired` events from server

**Accessibility**:
- Long-press on icon (500ms): opens a Toast Notification with the full effect name and remaining duration
- Color tint is secondary — icon shape must differ between buffs and debuffs

**When to Use**: Active status effects with a defined duration, managed by the Status Effects system.

**When NOT to Use**: Permanent character attributes (those belong in a character sheet). Cooldowns (use Cooldown Arc on the Skill Slot).

---

### Party Frame

**Category**: Data Display
**Used In**: HUD (right edge, up to 4 members)
**Status**: Draft

**Description**: A compact pill showing one party member's role icon, name, HP fill
bar, and member status. Frames are stacked vertically. The whole stack is hidden when
`IsSoloParty = true`. *(Corrected 2026-11-27 from `design/ux/party-panel.md` to match `hud.md` and `skill-system.md`.)*

**Specification**:
- **Frame dimensions**: 96 × 46dp pill, 8dp gaps (`hud.md` Party Frames — the authority for size and position)
- **Contents**: role icon (22×22dp), member name (11sp), HP bar 80 × 8dp (Resource Bar pattern, scaled), MemberStatus indicator
- **Leader crown**: 12dp crown at the top-right of the leader's pill (party-system.md CR-PS-8)
- **XP-ineligible mark**: when `xpEligible = false` on an Online member, the name dims and a small struck "XP" icon shows (shape, not colour alone)
- **MemberStatus states** (`hud.md` table): Online (fill), Dead (fill 0, skull overlay), Ghost (frozen fill, dotted border), OutOfZone (fill 0, "OUT" badge)
- **Tap**: picks the member as the friendly target for `SingleFriendly` skills (`skill-system.md`); never opens a screen. The Party Panel opens from the HUD Party button
- **Update trigger**: `PartyStateUpdate` (status, leader, eligibility) and `PartyMemberHealthUpdate` (HP)
- **Max count**: 4 frames (`MAX_PARTY_SIZE = 4`). Level, the Away timer and full status words live in the Party Panel (Party Member Row), not on the frame

**Accessibility**:
- HP bar uses numeric value (Resource Bar pattern applies)
- Status must be communicated by icon shape, not color alone

**When to Use**: Always-on party health monitoring during active sessions.

**When NOT to Use**: Large party displays or roster management — those belong in a dedicated party management screen.

---

### Target Frame

**Category**: Data Display
**Used In**: HUD (contextual — shown only when a hostile target is selected)
**Status**: Draft

**Description**: A panel showing the targeted enemy's name, level, and HP bar. Appears
when the player taps an enemy; dismisses when the player taps the frame itself, changes
target, or the enemy dies. The entire frame is a dismiss tap target.

**Specification**:
- **Trigger**: player taps a valid hostile entity in the game world → server confirms target selection
- **Contents**: enemy name (string), enemy level (int), enemy HP bar (Resource Bar pattern)
- **Dismiss**: tap anywhere on the frame; or enemy dies; or player taps a new target (frame updates to new target, does not hide)
- **Position**: upper-left quadrant (low-frequency tap zone per thumb-reach rules)
- **Tap target for dismiss**: the entire frame area (minimum 44dp tall)
- **HP update**: driven by `EntityHealthUpdate` from the server networking relevance layer

**Accessibility**:
- HP numeric value shown (Resource Bar accessibility rules apply)
- Dismiss tap is the full frame area — no small close button required

**When to Use**: While a hostile target is selected during combat.

**When NOT to Use**: Friendly targets (party members use Party Frame). Non-combat interactables (NPCs open interaction modals, not target frames).

---

### Loot Countdown Notification

**Category**: Feedback
**Used In**: HUD (loot assignment events)
**Status**: Draft

**Description**: A Toast Notification variant with an embedded pie-timer countdown
indicating the player's remaining time to pick up an assigned ground item. Multiple
notifications stack vertically. Each auto-dismisses when its timer expires or the
item is collected.

**Specification**:
- **Trigger**: `GroundItemAssigned` event from Zone Instancing
- **Contents**: item icon (24×24dp), item name (string), shrinking pie-timer fill (circular, clockwise)
- **Duration**: driven by the item's server-side assignment duration; the pie timer reflects this
- **Stack**: multiple simultaneous notifications stack above each other (newest on top); maximum 3 visible
- **Dismiss**: auto-dismiss on timer expiry or on `GroundItemCollected` event; no tap-to-dismiss
- **Position**: same fixed position as Toast Notifications (bottom-center or designated HUD zone)

**Accessibility**:
- Item name is always text — icon alone is insufficient
- Timer is the pie fill; no countdown number required (the fill is visible enough at the notification size)

**When to Use**: Ground item loot assignments only.

**When NOT to Use**: General notifications (use Toast Notification). Timer-based cooldowns (use Cooldown Arc).

---

### Context-Adaptive Overlay

**Category**: Feedback / Layout
**Used In**: HUD (chat panel background during combat)
**Status**: Draft

**Description**: A panel background that reduces opacity automatically during active
gameplay to reduce visual noise, then restores when new content arrives or the player
taps the panel. The text layer always remains at full opacity — only the background dims.

**Specification**:
- **Active state background opacity**: 70%
- **Dimmed state background opacity**: 30% (reached after 4s of no new events during active combat)
- **Restore trigger**: new content event (e.g., `PartyChatMessage`) OR player tap on the panel reading surface
- **Text layer**: always 100% opacity (WCAG AA contrast maintained against dimmed background)
- **Transition**: 300ms linear fade between states
- **Combat detection**: client-side — "active combat" = local player's auto-attack cycle timer is running

**Accessibility**:
- Text must remain at 4.5:1 contrast at the minimum background opacity (30%)
- Reduce Motion: skip the opacity transition (instant switch between 30% and 70%)

**When to Use**: Panels that must remain visible during gameplay but should not compete with world-space visuals.

**When NOT to Use**: Modals, full-screen overlays, or any element where reduced visibility creates confusion about availability.

---

### Safe Area Container

**Category**: Layout
**Used In**: All screens (HUD, Combat UI, all future screens) — including Login / Registration, Inventory
**Status**: Draft

**Description**: The root layout element of any screen that applies `Screen.safeArea`
insets before any child element is positioned. Ensures no interactive element is
obscured by the iPhone notch, Dynamic Island, or home indicator in landscape mode.

**Specification**:
- Applied in `Awake()` and recalculated in `OnRectTransformDimensionsChange()`
- Uses `RuntimePanelUtils.ScreenToPanel(panel, new Vector2(Screen.width, Screen.height))` to convert pixel insets to panel space (ADR-005 ApplySafeArea method)
- No pixel offsets are hardcoded — all insets come from `Screen.safeArea` at runtime
- All child positioning is relative to the safe area container, not the raw screen rect
- Must be applied before any child layout is computed

**Accessibility**:
- Non-negotiable for iOS — failure to apply safe area insets means tap targets may land under the notch, making them permanently unreachable

**When to Use**: Every screen. Every screen root element is a Safe Area Container.

**When NOT to Use**: Never skip. Even a debug screen needs safe area compliance.

---

### Tabbed Panel

**Category**: Navigation
**Used In**: NPC Shop (Buy tab / Sell tab)
**Status**: Draft

**Description**: A two-tab navigation element at the top of a modal screen that
switches the content area between two distinct views without closing the modal.
The selected tab has higher visual weight (filled background, bold label). Each tab
is a 44dp-tall tap target.

**Specification**:
- **Tab count at MVP**: 2 (Buy / Sell). Extend to more if future screens require, but validate layout at each count.
- **Tab height**: 44dp minimum (tap target)
- **Active indicator**: filled background or underline on the active tab; not color-only (active tab may also use bold text weight or uppercase label)
- **Content area**: full-width region below the tab bar; switches content on tap without animation (or with a 150ms cross-fade)
- **State persistence**: tab selection is not persisted between sessions (defaults to first tab on open)
- **Tab labels**: short (1–2 words); do not truncate

**Accessibility**:
- Active tab accessible state: "selected"
- Inactive tabs accessible state: "not selected"
- Tab bar accessible role: tab list

**When to Use**: Modal screens with two to four distinct views sharing context (same data set, different operations).

**When NOT to Use**: Top-level navigation (use a navigation bar or bottom tab bar). More than 4 tabs (use a scrollable content approach instead). Screens where the two views are completely unrelated.

---

### Scrollable Item List

**Category**: Layout
**Used In**: NPC Shop (Buy tab item list)
**Status**: Draft

**Description**: A vertically scrollable list of Item Row elements, optionally
organized with sticky section header labels. Momentum scrolling (iOS native feel).
No horizontal scrolling.

**Specification**:
- **Scroll direction**: vertical only
- **Section headers**: sticky (remain visible at the top of the scroll area as the user scrolls past items in that section); section header height: 28dp; text: 12pt, semi-bold
- **Item row height**: 56dp minimum (allows for icon + two text lines + padding)
- **Overscroll**: iOS rubber-band bounce on overscroll edges
- **Empty state**: if the list has no items, show a centered empty-state label ("No items available") — never show an empty scroll area
- **Loading state**: show skeleton placeholder rows (3–5) while data loads; replace with real rows when data arrives

**Accessibility**:
- Each list item is a single, named accessible element
- Screen reader reads: "[Item name], [price] gold" per row

**When to Use**: Lists of items where the count is variable and may exceed the visible screen area.

**When NOT to Use**: Short fixed-length lists (fewer than 5 items that always fit on screen — use a static layout instead). Grid layouts (use a 2-column grid variant for square items like an inventory).

---

### Item Row

**Category**: Data Display / Input
**Used In**: NPC Shop (Buy tab, Sell tab)
**Status**: Draft

**Description**: A single row or card showing an item's icon, name, and a numeric
value (buy price or sell price). Tapping the row selects it; a selected row has a
visible selection indicator (border or background tint). The row is the tap target —
no separate select button.

**Specification**:
- **Row height**: 56dp minimum
- **Contents**: item icon (32×32dp), item name (16pt), secondary info (price, stack count — 14pt, subdued color)
- **Selection state**: selected row shows a 2dp colored border or a 10% background tint; the border is the non-color indicator
- **Rarity indicator**: item rarity shown as a colored border on the icon + a rarity label badge (not color-only — see accessibility-requirements.md color audit)
- **Disabled state** (locked items): greyed-out row with lock icon; tap produces no selection; uses Locked Item State pattern
- **Two-line variant** (added 2026-11-27, `design/ux/npc-shop.md` Buy tab): 64dp row, 40dp icon; line 1 = row label (16pt) + the value right-aligned (never wraps); line 2 = secondary facts, 16pt Secondary Text (menu body text, accessibility-requirements.md), e.g. "You have 3 · Fits your gear". A row label may be a short string-table label when the full name does not fit (the full name then shows wherever the item is selected, and is the accessible name). At larger text sizes lines wrap and the row grows; nothing truncates

**Accessibility**:
- Accessible name: "[Item Name], [rarity], [price]"
- Selected state is announced on selection

**When to Use**: Any selectable item in a list context.

**When NOT to Use**: Grid cells (use a square variant). Non-selectable display items (omit tap handler and selection state).

---

### Quantity Selector

**Category**: Input
**Used In**: NPC Shop (Buy quantity, Sell quantity), Inventory (discard quantity)
**Status**: Draft

**Description**: An integer stepper control (− / value / +) that lets the player
choose a quantity within a defined range. A live total preview (quantity × unit price)
updates with every step. The confirm action is always a separate Confirm Button with
Spinner — the quantity selector never triggers a server action on its own.

**Specification**:
- **Components**: decrement button (−), numeric value display, increment button (+)
- **Button size**: minimum 44×44dp each
- **Range**: [1, selectorMax] per game rules (F-NS-4 in npc-shop.md)
- **Default value**: 1 (Buy); full stack count (Sell)
- **Boundary behavior**: decrement button disables at minimum (1); increment button disables at maximum
- **Live preview**: total cost/yield label updates on every step without network request; formula: `quantity × unitPrice`
- **Disabled state**: entire selector dims to 40% opacity and all buttons are non-interactive when `selectorMax = 0` (e.g., cannot afford even 1 unit)
- **Hold to repeat**: holding − or + repeats after 500 ms at 3 steps/s, and after 1,500 ms at 10 steps/s (npc-shop.md CR-SHOP-6 rule 12); stops at the bound or on release. Optional for the player — every value is reachable by taps
- **"1 / All" shortcut variant** (added 2026-11-27, `design/ux/npc-shop.md`): two extra 44pt buttons flanking the stepper that jump to the minimum and to the maximum. Used only where the maximum is the player's own stack (NPC Shop Sell); never on a spend-gold selector, so one tap can never commit all the player's gold

**Accessibility**:
- Accessible name for buttons: "Decrease quantity" / "Increase quantity"
- Value display accessible label: "[N] of [max]"
- No swipe gesture — only explicit button taps

**When to Use**: Any context where the player must select a numeric quantity before confirming a transaction.

**When NOT to Use**: Continuous values (use a Slider). Non-transactional counters. Quantities with no defined maximum (open-ended inputs use Input Field with Validation).

---

### Confirm Button with Spinner

**Category**: Input
**Used In**: NPC Shop (Confirm Buy, Confirm Sell), Enhancement (Confirm Attempt), Login / Registration (Log in, Create character), Inventory (Equip, Unequip, Use)
**Status**: Draft

**Description**: A primary call-to-action button that disables and replaces its label
with a spinner immediately on tap, before the server responds. Re-enables only when
the server response arrives. Prevents double-submission without any client-side lock
management.

**Specification**:
- **Default state**: enabled CTA button (high visual weight per primary button conventions)
- **On tap**: immediately disable, replace label text with a centered spinner; send network request
- **Re-enable trigger**: the server's result message for the request arrives, success or error (e.g. `BuyResult`, `SellResult`, `EnhancementAttemptResult`, `EquipResult`, `UseItemResult` / `UseItemRejected`)
- **Timeout**: if no server response after 10s, re-enable the button and show a Toast Notification ("Connection issue — try again")
- **Inline timeout variant**: on a screen that already has a status line for the action (Party Panel pending line), the timeout text "No answer from the server. Try again." goes on that line instead of a Toast; the button still re-enables (`design/ux/party-panel.md`, added 2026-11-27)
- **Timeout exception**: when a retry would be a new irreversible action rather than a repeat of the same one (Enhancement: a second attempt), the button stays disabled after the timeout; only the screen's exit re-enables, with a "Waiting for the server…" line instead of the toast (`design/ux/enhancement-screen.md`, added 2026-11-27)
- **Disabled condition** (pre-tap): the button must be pre-disabled when the action cannot be taken (e.g., `selectorMax = 0`, no item selected, item is locked). Pre-disabled state: 40% opacity, no spinner.
- **Do not** optimistically update any displayed balance or inventory — wait for the server response

**Accessibility**:
- While spinner is active: accessible label changes to "Processing…" or "[Action]: in progress"
- Re-enable restores the original accessible label

**When to Use**: Any action that sends a network request and waits for a server commit before the player can re-attempt.

**When NOT to Use**: Instant local-only actions (use Touch Toggle or Expand/Collapse). Actions that require secondary confirmation (wrap in Destructive Confirmation Overlay first; the inner confirm button then uses this pattern).

---

### Locked Item State

**Category**: Data Display
**Used In**: NPC Shop (Sell tab — locked equipment slots), Inventory (slots mid-enhancement)
**Status**: Draft

**Description**: An Item Row displayed in a greyed-out visual state with a lock icon
overlay, communicating that the item is visible but currently cannot be interacted
with due to a deliberate player protection (e.g., item is locked to prevent accidental
sale). Tap produces no selection or action.

**Specification**:
- **Visual treatment**: item icon and text at 40% opacity; lock icon (16×16dp) in the bottom-right corner of the item icon
- **Tap behavior**: no action. By default no selection highlight, optionally a Toast Notification explaining the lock ("Item is locked — unlock in inventory to sell"). A screen with a detail panel may instead allow selection so the panel shows the item with the lock reason and no actions (Inventory: "Being enhanced.", inventory-screen.md)
- **Lock icon**: must use a shape icon (padlock silhouette), not color alone, to communicate the locked state
- **Unlock path**: defined by the inventory system; the NPC Shop does not provide an unlock flow — it only shows the state

**Accessibility**:
- Accessible label: "[Item Name] — locked. Cannot sell while locked."
- Dimmed state is not sufficient for screen readers — the label must explicitly state "locked"

**When to Use**: Any item that the player has deliberately locked and that should remain visible (not hidden) to avoid false impressions of item loss.

**When NOT to Use**: Items that are unavailable for a different reason (out of stock, level-locked, insufficient currency). Those use a different disabled state treatment appropriate to the context.

---

### Destructive Confirmation Overlay

**Category**: Modal
**Used In**: NPC Shop (scroll purchase confirmation before BuyRequest), Enhancement (attempts with destruction chance ≥ 35% only — `design/ux/enhancement-screen.md`), Login / Registration (class confirmation before RegistrationRequest), Inventory (discard sheet, accessory merge)
**Status**: Draft

**Description**: A full-screen blocking overlay that presents a summary of the
irreversible action the player is about to take, and requires an explicit secondary
tap to proceed. Dismissing the overlay (via Cancel) returns the player to the previous
state with no action taken. No action is sent to the server until the player confirms
in this overlay.

**Specification**:
- **Trigger**: player taps the primary Confirm Button for a destructive or high-stakes action
- **Layout**: semi-transparent backdrop (60% black), centered card; card contains: action summary, key data (item name, cost, risk probabilities), Cancel button, Confirm button
- **Cancel**: dismisses overlay with no action; accessible as "Cancel" and via the back gesture
- **Confirm**: sends the network request using Confirm Button with Spinner pattern (the confirm inside this overlay is itself a Confirm Button with Spinner)
- **Confirm button style** (added 2026-11-27, `design/ux/npc-shop.md`): Danger style only when the action destroys or discards something (discard, merge, enhancement at ≥ 35%). For a final but non-destructive action (NPC Shop non-refundable scroll purchase) the Confirm button uses the normal primary style; the body text carries the warning
- **Backdrop tap**: dismisses as Cancel
- **Animation**: card fades and scales in (200ms); reverses on dismiss
- **No timeout**: this overlay does not auto-dismiss. Player must make an explicit choice.
- **Risk data**: when applicable (Enhancement), display `P_s` (success %) and `P_d` (destruction %) prominently. If `P_d ≥ 0.35`, apply Risk Warning Badge pattern to the destruction probability display.

**Accessibility**:
- When overlay opens, focus moves to the first interactive element (Cancel button)
- Overlay must be announced: "Confirmation required: [action summary]"
- Cancel and Confirm must both be reachable without dismissing the overlay

**When to Use**: Any action that is irreversible from the player's perspective (gold spent, item consumed, item potentially destroyed).

**When NOT to Use**: Reversible actions or low-stakes confirmations. Do not wrap routine actions in this overlay — it loses meaning through overuse.

---

### Risk Warning Badge

**Category**: Feedback
**Used In**: Enhancement (when destruction probability P_d ≥ 0.35)
**Status**: Draft

**Description**: A visual treatment applied to a data display element when a numeric
risk value exceeds a design-defined threshold. Communicates elevated risk beyond the
baseline through a colored border, a warning icon, and an explicit label — not color
alone.

**Specification**:
- **Trigger threshold**: `P_d ≥ 0.35` (destruction probability at +4 and above)
- **Visual treatment**:
  - 2dp warning-colored border applied to the affected element
  - Warning icon (⚠ or equivalent) placed adjacent to the risk percentage text
  - Optional: bold text weight on the risk percentage itself
- **Non-color indicator**: the warning icon is the primary signal; the border color is secondary
- **Removal**: badge disappears when risk falls below threshold (e.g., player changes item selection)
- **No animation**: badge appears/disappears instantly — no transition (it represents a persistent state, not a momentary event)

**Accessibility**:
- Warning icon must have an accessible label: "High destruction risk"
- Border color must differ from the border used for selection state (do not reuse selection border style for risk)

**When to Use**: Any context where a real-time numeric risk value exceeds a threshold the player should notice before confirming.

**When NOT to Use**: Static risk displays (items always have the same risk at a given level — the badge is relevant only when the player has selected a specific combination). Non-risk errors (use Toast Notification or Shake Feedback instead).

---

### Outcome Animation

**Category**: Feedback
**Used In**: Enhancement (SUCCESS or DESTRUCTION result)
**Status**: Draft

**Description**: A distinct VFX sequence + text label that plays immediately after a
binary irreversible outcome is committed by the server. Success and failure outcomes
use visually opposite animations so the result is unambiguous even before the player
reads the label.

**Specification**:
- **Trigger**: `EnhancementAttemptResult` received with `outcome: SUCCESS` or `outcome: DESTRUCTION`
- **Success sequence**: Enhancement Gold `#D4AF37` flash + upward spark burst + item pulse 1.0 → 1.06 → 1.0 + label "▲ Success" in Primary Text bold (upward motion cue) *(updated 2026-11-27, `design/ux/enhancement-screen.md`: gold, not green / blue)*
- **Destruction sequence**: screen-wide dark red `#8B1A1A` vignette + crack effect (item shatters downward) + label "✕ Destroyed" in Primary Text bold (downward motion cue); the empty item frame is always shown afterwards *(updated 2026-11-27)*
- **Label colour**: Primary Text, never green / red text (Danger on Panel Dark fails small-text contrast); the ▲ / ✕ glyph and motion direction carry the meaning
- **Duration**: 1.5s; non-skippable (server result is committed; player must see the outcome). Enhancement precedes it with a fixed 1.0 s suspense beat
- **Label**: text label is always shown alongside the VFX — VFX alone is insufficient
- **Post-animation**: inventory and stats update to reflect the committed outcome (no further server request needed — the result message carries the new state)

**Accessibility**:
- Success vs. destruction are differentiated by animation direction (up vs. down) in addition to color
- Label text meets 4.5:1 contrast against the overlay background
- Reduce Motion: replace particle VFX with a full-opacity label flash (200ms pulse); direction cue via text position (success label moves up slightly, destruction label down)

**When to Use**: Binary irreversible outcomes with emotional weight. Do not overuse — this pattern commands player attention.

**When NOT to Use**: Routine transaction results (NPC shop Buy/Sell confirmations use Toast Notification instead — the outcome is expected and low-stakes).

---

### Persistent Chat Panel

**Category**: Layout
**Used In**: HUD (party chat, visible during active play when in a party)
**Status**: Draft

**Description**: An always-visible scrollable message history panel positioned in the
HUD. The reading surface is passive — tapping it does not open the keyboard. A
dedicated Compose Button is the only keyboard trigger. The panel opacity adapts during
combat (see Context-Adaptive Overlay pattern).

**Specification**:
- **Position**: bottom-center of safe area, between the joystick zone (left) and Combat UI skill buttons (right)
- **Dimensions**: defined by HUD GDD (CR-HUD-16); must not overlap the virtual joystick activation area
- **Message display**: last `CHAT_HISTORY_DISPLAY_COUNT` messages; each line: `SenderName` + ": " + message text; long messages wrap within panel width (no horizontal scroll)
- **Auto-scroll**: new message arrival auto-scrolls to bottom; suppressed if the player has scrolled up (restored when player scrolls to bottom or sends a message)
- **Reading surface tap**: does not open keyboard; restores combat opacity if dimmed (Context-Adaptive Overlay)
- **Combat opacity**: see Context-Adaptive Overlay pattern — background dims 70% → 30% after 4s of no new messages during combat
- **Minimum font size**: 12pt *(Party Chat Panel: 14sp default, 12–20 adjustable, 2026-11-27)*
- **Safe area**: left and bottom edges anchored to `Screen.safeArea` bounds
- **Own-line states** *(added 2026-11-27, `party-chat-panel.md`)*: **Sending** = 60% opacity + clock icon, shown the moment Send is tapped; **Sent** = a normal line once the echo arrives (matched to the oldest waiting line with the same text); **Failed** = ⚠ before the name + a second line "Not sent: {reason}." in Danger text, never removed from the history. Answers without text (rejection, throttle) match the oldest waiting line; no echo in 10 s = failed. **Matching queue** (review fix 2026-11-27): waiting lines form a first-in, first-out queue; a line that failed for "no answer" stays in it, so a late echo turns it Sent and a late rejection replaces the reason, never landing on the next line; emptied on zone change, reconnect and party end
- **Local lines**: italic Secondary Text with no name ("Reconnected to party chat.")
- **"New ↓" chip**: shown at the bottom-right corner when lines arrive while scrolled up (12sp, 20dp tall visual inside an invisible 44 × 44dp tap area, so it hides little of a short column); tap jumps to the bottom
- **History length**: `CHAT_HISTORY_DISPLAY_COUNT` = 50; the oldest is dropped

**Accessibility**:
- Text must maintain 4.5:1 contrast at minimum (30%) background opacity
- Scroll position is communicated by standard scroll indicator
- New lines from others are announced politely as "{Name}: {text}"; failures as their reason text

**When to Use**: In-session party communication where the player must be able to read messages without leaving the gameplay context.

**When NOT to Use**: Asynchronous messaging (friend chat, mail) — those belong in dedicated screens, not the HUD.

---

### Compose Button

**Category**: Input
**Used In**: HUD (party chat panel)
**Status**: Draft

**Description**: A small dedicated button at the edge of the chat panel that is the
sole trigger for opening the soft keyboard. The chat reading surface itself never
opens the keyboard on tap — this prevents accidental keyboard open during combat input.

**Specification**:
- **Position**: top-right corner of the chat panel (furthest from the joystick dead zone). **Narrow variant** *(2026-11-27, `party-chat-panel.md`)*: where there is no panel (chat corridor < 140dp), the button stands alone, centered in the corridor between the joystick zone and the skill bar, 8dp above the bottom safe edge. Bottom-center notifications (loot) sit above the Compose button, never over it
- **Size**: minimum 44×44dp tap target; visual icon may be smaller (e.g., 24×24dp pencil icon)
- **Behavior on tap**: activates the Input Field (see Input Field with Validation), raises the iOS soft keyboard
- **Visibility**: always visible while the chat panel is shown (never hidden on inactivity)
- **Icon**: pencil or compose icon — must not be confused with a close button

**Accessibility**:
- Accessible name: "Compose message"
- Must be reachable in logical tab order after the chat reading area

**When to Use**: Any read-heavy panel that must prevent accidental keyboard activation during active gameplay.

**When NOT to Use**: Screens where keyboard activation on field tap is expected (standard form inputs). The Compose Button is a specialized safeguard for gameplay-adjacent panels.

---

### Input Field with Validation

**Category**: Input
**Used In**: HUD (party chat input when compose mode is active), Login / Registration (Username, Character name)
**Status**: Draft

**Description**: A single-line text input field that enforces dual limits (codepoint
count and UTF-8 byte count independently). The send action is disabled while the field
is empty or either limit is exceeded. The Character Counter pattern is displayed inline.

**Specification**:
- **Codepoint limit**: `PARTY_CHAT_MAX_CODEPOINTS` (128 at MVP)
- **Byte limit**: `PARTY_CHAT_MAX_BYTES` (defined in party-chat.md)
- **Send button**: enabled only when `fieldText.Length > 0 AND UTF8ByteCount ≤ MAX_BYTES AND codepointCount ≤ MAX_CODEPOINTS`
- **Send trigger**: Send button tap OR keyboard Return key
- **Post-send**: field clears; keyboard remains open (supports rapid follow-up messages)
- **Keyboard dismiss**: player dismisses explicitly — back gesture, tap outside field, or a cancel button; do NOT auto-dismiss keyboard after send
- **Validation enforcement**: both limits enforced character-by-character as the player types; input stops at whichever limit is reached first, so a valid field never goes over either *(corrected 2026-11-27, `party-chat-panel.md`: "when both limits are simultaneously hit" let one limit be passed)*. Send stays enabled at exactly the limit
- **Paste** *(2026-11-27)*: line breaks and other control characters become spaces; the text is cut at the first limit, at a character boundary
- **On send** *(2026-11-27)*: leading and trailing spaces are trimmed; a field of only spaces counts as empty

**Accessibility**:
- Accessible role: text field
- Field accessible label: "Chat message input"
- Character counter (see Character Counter pattern) provides live character count for screen readers

**When to Use**: Any text input with enforced length limits where both character and byte counts matter independently.

**When NOT to Use**: Numeric-only inputs (use Quantity Selector). Free-form inputs with no length constraint (remove the Character Counter).

---

### Character Counter

**Category**: Feedback
**Used In**: HUD (party chat input field), Login / Registration (Character name)
**Status**: Draft

**Description**: A live counter displayed inside or below an input field showing the
current codepoint count against the maximum. Turns amber near the limit and red at it.
Input stops at the limit; a message exactly at the limit is valid, so send stays enabled.

**Specification**:
- **Format**: `[current]/[max]` — e.g., "0/128" → "64/128" → "128/128"
- **Position**: bottom-right corner of the input field, or immediately below it
- **Normal state**: subdued color (60% opacity), 12pt font *(Party Chat Panel: 14sp, Secondary Text, tabular digits)*
- **Near-limit state** *(added 2026-11-27)*: Warning amber from max − 10
- **At-limit state**: full opacity, red tint, bold weight. **Send stays enabled** — exactly the limit is valid (`party-chat.md` AC-PC-6b). *(Corrected 2026-11-27, `party-chat-panel.md`; previously "send button disables simultaneously".)*
- **Byte limit reached first** (multi-byte characters): same at-limit treatment; input stops, so the field never goes over and send stays enabled
- **Counter updates**: on every keystroke

**Accessibility**:
- Screen reader should announce the count at intervals (every 10 characters) and when the limit is reached
- At-limit state accessible announcement: "Character limit reached — [N] of [max] characters"

**When to Use**: Any input field with a character or byte limit where the player should be aware of how much space remains.

**When NOT to Use**: Short inputs with generous limits where the count is not a meaningful concern (password fields, search bars with a 256-char limit).

---

### Keyboard-Slide Layout Shift

**Category**: Layout
**Used In**: HUD (party chat panel when keyboard is raised)
**Status**: Draft

**Description**: A panel or layout region that animates upward in sync with the iOS
soft keyboard slide-in animation when the keyboard raises, ensuring the input field
and relevant content remain visible above the keyboard. Reverses when the keyboard
dismisses.

**Specification**:
- **Shift trigger**: iOS keyboard `UIKeyboardWillShowNotification` (or equivalent Unity keyboard event)
- **Shift amount**: panel bottom edge anchored 10dp above keyboard top edge
- **Animation timing**: matches the iOS keyboard animation duration and curve exactly (system-provided values — do not hardcode a duration)
- **Shift constraint**: the "must not overlap joystick" layout constraint is suspended while the keyboard is active; the player is not using combat controls while typing
- **Restore**: keyboard dismiss → panel returns to default position with the same animation (matches keyboard slide-out)
- **No static offset**: offset is computed at runtime from the keyboard frame, not hardcoded
- **Split variant** *(added 2026-11-27, `party-chat-panel.md`)*: instead of raising one block, the content splits: the history becomes a column under the HP cluster (x 8–184 on the SE) and the input row (field + counter, Send, close keyboard) sits center, its bottom 10dp above the keyboard. Used where a raised block would cover top-center HUD elements (death panel, target frame). With a taller keyboard the row rises and the column shortens (at least 1 line, else the column hides); the row is drawn over the elements it reaches (death panel, alive invite banner). Set `hideMobileInput = true` on the UI Toolkit field so iOS adds no text bar of its own

**Accessibility**:
- Reduce Motion: shift is instant (0ms) rather than animated
- The input field must remain fully above the keyboard at all times — partial obstruction is not acceptable

**When to Use**: Any panel with an active text input field that the player uses while the game world is still active (i.e., the input does not full-screen / does not push all game UI off screen).

**When NOT to Use**: Dedicated full-screen input screens (character naming, search) where it is appropriate for the keyboard to overlay a minimal or empty background.

---

### Chat Preview Lines

**Category**: Feedback
**Used In**: Party Chat Panel, narrow layout (`design/ux/party-chat-panel.md`)
**Status**: Draft

**Description**: Where there is no room for a chat panel, the newest messages show
briefly as text strips over the game, readable without a tap, then fade. Touches pass
through them, so they never take a combat input. The full history is one tap away
(Compose Button).

**Specification**:
- **Position**: under the player's HP cluster (x 8–184 on the SE, from y 96), growing downward; newest at the bottom
- **Count**: the newest 3 messages; a 4th removes the oldest strip
- **Each strip**: one message (`Name: text`, 14sp, Primary Text, 1dp shadow) on Panel Dark at 60%; at most 2 lines, then "…"
- **Lifetime**: fades out 8 s after the message arrived (300 ms fade); in 120 ms fade + 8dp rise
- **Touch**: `PickingMode.Ignore`; touches reach the game (the joystick can spawn under a strip)
- **After a hidden period** (a pushed screen): up to the 3 newest unseen messages show with fresh timers
- **Typing**: the strips crossfade (150 ms) into the full history column (Keyboard-Slide Layout Shift, split variant)

**Accessibility**:
- 8 s on screen (above the 4 s reading minimum); everything remains in the history
- 4.5:1 contrast against the 60% strip over the brightest backdrop
- Reduce Motion: fade only, no rise

**When to Use**: Gameplay-adjacent messages on screens too narrow for a persistent panel, where reading must not cost a tap.

**When NOT to Use**: Messages that need an answer (use Timed Prompt Banner) or that must stay until seen (use Over-HUD Notice Card).

---

### Password Field

**Category**: Input
**Used In**: Login / Registration (`design/ux/login-registration.md`)
**Status**: Draft

**Description**: A masked single-line text input with a show/hide toggle beside it.

**Specification**:
- Secure keyboard; autocorrect and auto-capitalize off; maximum length from config (`PASSWORD_MAX_LENGTH`); the value is sent as entered (never trimmed, never hashed on the client)
- Eye toggle: 44pt button beside the field; tap toggles masking; keyboard and focus stay on the field
- Masked again every time the surface opens; the value is cleared on every failed submit and when the player leaves the surface
- Never logged, stored, or put into any event

**Accessibility**:
- Toggle accessible label flips "Show password" / "Hide password"
- Field accessible label names the field ("Password", "Confirm password"); the value is never read aloud while masked

**When to Use**: Any secret text input.

**When NOT to Use**: Non-secret inputs, even short ones.

---

### Form Banner

**Category**: Feedback
**Used In**: Login / Registration
**Status**: Draft

**Description**: A one-line (wrapping to two) message strip at the top of a form that reports the result of a submit: server errors, connection failures, or an info message.

**Specification**:
- Hidden when there is no message; one message at a time (a new one replaces the old)
- Tone: error (Danger Alert icon) or info (neutral icon); the text is always Primary Text (`#E8E6DF`) — red is never used for the text itself (Danger Alert on Panel Dark is about 4.3:1, below 4.5:1)
- Does **not** auto-dismiss and is not interactive; it clears when the player edits any field or starts a new submit
- Appears with a 150 ms fade (instant with Reduce Motion)

**Accessibility**:
- Announced when it appears (when screen reader support exists)
- Icon + text, never color alone

**When to Use**: Results of a form submit that are not tied to one field.

**When NOT to Use**: Errors about one field (use Inline Field Error). Non-blocking in-game notices (use Toast Notification).

---

### Inline Field Error

**Category**: Feedback
**Used In**: Login / Registration, Inventory (requirement line styling)
**Status**: Draft

**Description**: A short error under its input field, plus a red field border, for a problem with that field's value.

**Specification**:
- 14pt Primary Text with a Danger Alert icon; the field border turns Danger Alert
- Local checks show it when the field loses focus (not on every keystroke); server answers show it at once
- Clears as soon as the field becomes valid
- May wrap to two lines; never truncates

**Accessibility**:
- Icon + text + border, never color alone
- Announced when it appears; associated with its field

**When to Use**: Validation errors for one field.

**When NOT to Use**: Errors that are not about one field (use Form Banner).

---

### Selectable Card

**Category**: Input
**Used In**: Login / Registration (Register 2/2 class cards)
**Status**: Draft

**Description**: A large chamfered card in a single-choice group; tapping it selects it and deselects the others.

**Specification**:
- Exactly one card selected at most; none preselected when the choice is permanent
- Selected state: border in UI Interactive Blue + check mark; tapping the selected card again does nothing
- Feedback: light haptic; border change 100 ms + scale pop to 1.03 (border change only with Reduce Motion)
- Touch target is the whole card (well above 44pt)

**Accessibility**:
- Accessible label states the content and the state ("Warrior, Damage and Tank, selected")
- Selection is shown by check mark + border, never color alone

**When to Use**: Choosing one of a few options that need room to explain themselves (class, mode).

**When NOT to Use**: Binary settings (use Touch Toggle). Long lists (use Scrollable Item List).

---

### Blocking Progress Overlay

**Category**: Modal
**Used In**: Login / Registration (Connecting state)
**Status**: Draft

**Description**: A dimming overlay that blocks the surface beneath it while a multi-step background operation runs, with a spinner, a status line, and an optional Cancel.

**Specification**:
- Status line changes with the operation's phase ("Logging in…", "Server starting…", "Entering world…"); an optional second line shows retry progress ("Retrying — attempt N of M")
- Cancel (≥44pt) is shown only in phases where cancelling is safe and meaningful; cancelling returns to the surface beneath with no error
- Fade in / out 150 ms; the spinner keeps turning with Reduce Motion (it shows status)
- Ends by handing off to the next screen or by returning to the surface beneath with a Form Banner

**Accessibility**:
- Status line changes are announced
- Never time-limited from the player's side

**When to Use**: Operations that take seconds and must not be interrupted by other input (login, zone entry).

**When NOT to Use**: One quick request on one button (use Confirm Button with Spinner).

---

### Item Slot

**Category**: Data Display / Input
**Used In**: Inventory (bag grid, gear column — `design/ux/inventory-screen.md`); Enhancement (picker strip — `design/ux/enhancement-screen.md`); NPC Shop (Sell tab bag grid — `design/ux/npc-shop.md`); planned: Loot Table discard modal
**Status**: Draft

**Description**: A square cell holding one item (or nothing) in a grid. It is the shared building block for every screen that shows bag or gear slots.

**Specification**:
- Size: 64pt when the screen's safe width is ≥ 704pt **and** its safe height is ≥ 372pt, otherwise 56pt (an 844 × 390 iPhone has a 369pt safe height — `design/ux/npc-shop.md` review A3, 2026-11-27); gear slots 52pt; 8pt gutters between cells. Visual = tap target
- Content: item icon; tier border (border colour by `GearTier`, from the active colourblind palette); quantity badge bottom-right when quantity > 1; `+N` level badge top-left — `EnhancementLevel` when > 0, or `AccessoryLevel` (always) for a Ring / Necklace (inventory-screen.md "Level badge"); badges 14pt bold on a dark plate, capped at 125% text scale
- Level badge colour bands (art bible §4; user decision 2026-11-27, enhancement-screen.md): +1–+3 Primary Text, +4–+7 Enhancement Gold `#D4AF37`, +8–+10 Ascension White `#F0EFE8`; the number is the main signal
- Strip variant: one horizontally scrolling row (e.g. the Enhancement picker); a swipe that starts on a slot never selects it
- Empty: blank cell, or a faint category outline for a gear slot (e.g. a helmet shape)
- Locked: Locked Item State (lock icon + 40% dim), ignores taps that would act on the item
- Unavailable for this screen (added 2026-11-27, `design/ux/npc-shop.md`): 40% dim, **no** lock icon, ignores taps — the item is shown so the bag keeps its layout, but the screen cannot act on it (e.g. a scroll on the NPC Shop Sell tab). The screen must make the reason clear elsewhere (the shop never offers it; VoiceOver adds "can't be sold")
- Selected: selection ring + thicker border; tapping the selected slot again deselects. A slot tap never sends a request
- Highlighted (a screen asks the player to look here): ring + small corner dot
- Optional long-press (screen decides): a progress ring fills during the hold; finger movement > 10pt cancels; medium haptic on completion
- Pending request on this slot: small spinner, ignores taps
- Content changes from the server: icon swaps instantly with a 150 ms brightness flash (no flash under Reduce Motion)

**Accessibility**:
- Label: "{name}, plus {N}, {tier} {slot}, slot {index}" + state ("selected", "being enhanced", "empty", "{qty} potions")
- Tier is never conveyed by border colour alone: the screen must also show the tier name somewhere (the inventory item card does)
- Selection, lock and highlight each have a shape cue in addition to colour

**When to Use**: Showing bag or gear slots where position matters (slot index, gear slot).

**When NOT to Use**: Lists of catalog items with prices (use Item Row); long, scrolling lists.

---

### Stat Delta Row

**Category**: Data Display
**Used In**: Inventory (item card); Enhancement (gains line, inline variant)
**Status**: Draft

**Description**: One row per stat in an item card: the item's value and its change against a reference item (normally the item equipped in the same gear slot).

**Inline before → after variant** (added 2026-11-27, `design/ux/enhancement-screen.md`): `ATK 40 → 44`, entries separated by " · " and wrapping as a line; used to show what an action will change rather than a comparison with another item. No arrows or colour — the "→" and the two values carry it.

**Specification**:
- Layout: stat abbreviation (≤ 4 characters per locale), value, then the change: `▲ +3`, `▼ −2` or `= 0`
- Arrows coloured Success Green / Danger Red / grey; the numbers stay Primary Text bold (contrast)
- Values include the enhancement bonus when the client can compute it (inventory-screen.md OQ-INVS-5)
- No reference item (empty gear slot): every stat shows as a gain. Reference stat absent on the new item: shown as a loss down to 0
- Values update instantly — no counting animation (art bible 7.4)

**Accessibility**:
- Direction is carried by arrow + sign, never colour alone
- Label: "Defense 18, up 4"

**When to Use**: Comparing a candidate item against what it would replace.

**When NOT to Use**: Live resource values (use Resource Bar); stats with no comparison (plain text rows).

---

### Target-Pick Banner

**Category**: Input
**Used In**: Inventory (Move)
**Status**: Draft

**Description**: A temporary mode in which the next tap on a valid target completes an action started elsewhere, shown by a strip with an instruction and Cancel. It replaces drag-and-drop on touch screens.

**Specification**:
- Entered from an explicit action button (e.g. "Move"); the strip replaces a footer or toolbar and reads "Tap a {target} to {verb} to" + Cancel (44pt)
- The source element pulses at 1 Hz (static thick outline under Reduce Motion)
- The next tap on a valid target sends the request once and exits the mode; tapping the source again, Cancel, Close, or an element outside the target set exits without sending
- Display-only reorderings (sort) switch back to the true order while the mode is active, so the target the player taps is the real one

**Accessibility**:
- The instruction is announced when the mode starts
- No timer: the mode waits for the player

**When to Use**: Two-step actions that need a source and a destination on the same screen (move, swap).

**When NOT to Use**: Choosing among a few fixed options (use a sheet or Long-Press Context Menu); destructive actions (add a Destructive Confirmation Overlay).

---

### First-Use Rules Card

**Category**: Modal
**Used In**: Enhancement (destruction rule — `design/ux/enhancement-screen.md`)
**Status**: Draft

**Description**: A one-time card shown before a screen opens for the first time, stating a rule the player must know before their first action there — usually one with a permanent cost. It is not a tutorial: one or two sentences, one button.

**Specification**:
- Trigger: the screen's first open for this character; the card shows before the screen, over a dimmed backdrop
- Content: a title, ≤ 2 short sentences, and one button "I understand" (44pt tall). No "don't show again" option — it never shows again anyway
- Dismiss: only the button (no backdrop tap, no back gesture), so the rule is read once; then the screen shows
- Storage: a device flag keyed by character ID (reappears after a reinstall — harmless)
- The same rule stays on the screen afterwards in short form (e.g. a footnote), so the card is never the only place it is written
- Animation: Destructive Confirmation Overlay timing (fade + scale, 200 ms; fade only under Reduce Motion)

**Accessibility**:
- Focus moves to the card text, then the button; announced as "Before you start: [rule]"
- Text ≥ 16pt; no time limit

**When to Use**: A rule with an irreversible consequence that a new player could not guess (item destruction at every level).

**When NOT to Use**: Repeatable confirmations (use Destructive Confirmation Overlay); tips or feature tours (onboarding's job); anything the player needs again later (put it on the screen).

---

### Status Countdown Panel

**Category**: Feedback
**Used In**: Death Overlay (`design/ux/death-overlay.md`), Party Panel header (inline variant, `design/ux/party-panel.md`)
**Status**: Draft

**Description**: A small, non-interactive panel that counts down to an event the server ends, not the client. It tells the player what state they are in and how long it lasts, without asking them to do anything.

**Specification**:
- Content: a heading (the state), a countdown line ("… in {N} s"), and an optional secondary line
- Seed: from the server message; the client counts down from **elapsed real time**, never frames, so backgrounding or a slow frame doesn't drift it
- Gap: when the local count reaches 0 before the server's confirmation, the last number ("1 s") is held for a 300 ms grace (normal confirm latency never flashes the gap text); then the line switches to a gap text ("Respawning…") and stays until the confirmation or a transport-layer timeout. It never shows "0 s"
- Early confirmation ends the panel at once, whatever number is showing
- Numbers change instantly (no tick animation, no sound); tabular digits
- Absorbs taps on itself with no action, so stray taps don't fall through
- Enter: fade 180 ms ease-out, no slide; exit: 100 ms linear fade
- **Inline variant** (added 2026-11-27, `design/ux/party-panel.md`): one line inside another screen's header ("Defeated · Respawning in {N} s" / "Defeated · Respawning…"), same clock, grace and gap rules as the panel it mirrors; no own enter/exit animation, no tap absorption (it sits in a header)

**Accessibility**:
- Announce once on entry (state + seconds) and once on exit; no per-tick announcements; the countdown label can be focused to read the current value
- State is carried by words, never colour alone

**When to Use**: A wait the player can't skip and the server decides (respawn).

**When NOT to Use**: Waits the player can cancel (use Blocking Progress Overlay); client-owned timers such as cooldowns (use Cooldown Arc).

---

### Over-HUD Notice Card

**Category**: Modal
**Used In**: Enhancement (Late result, missed result — `design/ux/enhancement-screen.md`), Death Overlay (ghost death — `design/ux/death-overlay.md`)
**Status**: Draft

**Description**: A one-time modal card over the HUD that tells the player about something that happened while they couldn't see it (a result after the screen closed, a death while disconnected).

**Specification**:
- Content: a title, a short body, one primary button ("OK" / "Continue", ≥ 44pt tall)
- Record: a device record keyed by character ID, with `learnedAt` (device time when the client learned of the event), is saved when the event becomes known and deleted only when the player dismisses the card, so a crash brings it back at the next world load
- Timing: shows only when the HUD is the top screen (no other screen or overlay open) **and** the character is in the town hub; otherwise it waits. Several waiting cards, of any kind, show one at a time, ordered by `learnedAt`, oldest first
- Blocks HUD input until dismissed; no backdrop tap dismissal
- Never shown on login or connection screens
- Animation: fade + scale, 200 ms; close 100 ms fade; fade only under Reduce Motion

**Accessibility**:
- Focus starts on the title, then body, then the button; text scales to 150% and the card grows in height

**When to Use**: The player missed an outcome that matters to them and would otherwise be confused later.

**When NOT to Use**: Live feedback the player can see as it happens (use Toast Notification or the screen's own result state); rules before a first action (use First-Use Rules Card).

---

### Party Member Row

**Category**: Data Display
**Used In**: Party Panel (`design/ux/party-panel.md`)
**Status**: Draft

**Description**: One member in a full party roster: everything the HUD Party Frame has no room for, in words.

**Specification**:
- Height 56dp (72dp when line 2 wraps); rows in join order, 4dp apart; the local player's row says "(you)"
- Line 1: role badge 22dp, name 14sp, leader crown, "Lv.{N}"
- Line 2: HP bar 120 × 8dp for Online and Dead (empty) members; for others the status in words: "Away m:ss" (Ghost, client estimate, never "0:00"), "In another zone", "Dead"
- Right side of line 2: "No XP · level range" when `xpEligible = false` on an Online member; wraps under the HP bar when it doesn't fit (status rows never carry it)
- Display only at MVP (no row actions); updates instantly, no animation except the join fade (180 ms) and leave fade (100 ms)

**Accessibility**:
- One label per row: "{name}, leader, {role}, level {N}, health {P} percent" / "…, away, about {M} minutes left" / "…, no XP, outside level range"
- Status, leadership and eligibility are words or labelled icons, never colour alone

**When to Use**: A roster screen where the player needs the full state of each member.

**When NOT to Use**: Always-on HUD display (use Party Frame).

---

### Player Card

**Category**: Input
**Used In**: HUD, Zone B (`design/ux/party-panel.md`)
**Status**: Draft

**Description**: A small card that appears after the player taps another player's character in the world, offering the one social action available on that player.

**Specification**:
- 220 × ~104dp, at the target-frame anchor (Zone B); replaces the target frame while shown, without changing the target
- Line 1: name (14sp Bold) + ✕ (44dp); line 2: "Lv.{N}"; then one 44dp action button ("Invite")
- Variants: the player is in your party → "In your party", no button; your party is full → button disabled with "Your party is full."
- Closes on: the action, ✕, a tap anywhere else (that tap also does its normal job), 5 s with no touch, the player leaving relevance, or the local player's death. Never shown while the local player is dead
- Animation: the target frame's timing (100 ms slide-down 12dp + fade in; 80 ms fade out); fade only under Reduce Motion
- The action's answer comes back as a Toast; the card doesn't wait for it

**Accessibility**:
- Label "{name}, level {N}"; the button "Invite {name} to your party"

**When to Use**: A single, immediate action on another player found in the world.

**When NOT to Use**: Several actions or anything destructive (use a sheet or Destructive Confirmation Overlay); enemies (use Target Frame).

---

### Timed Prompt Banner

**Category**: Input
**Used In**: Party Invite Banner (`design/ux/invite-banner.md`)
**Status**: Draft

**Description**: A prompt that arrives on its own, from the server, on the top UI layer, above the HUD and every screen. It asks for one of two answers before a server-set deadline, and doesn't block play while it waits.

**Specification**:
- 280 × 106dp, top-center. On the HUD it takes the Zone B slot and pushes Zone B content (target frame, buff tray, player card) down below it; while dead it sits below the death panel; on a pushed screen it sits top-center over the screen
- Line 1: icon + who (14sp Bold) + time left ("{N} s", 14sp, tabular digits); line 2: what it is (14sp Secondary); then two 128 × 44dp buttons: decline-type secondary on the left, accept-type primary on the right; a 4dp time bar drains along the bottom edge, amber at ≤ 10 s
- The timer counts to the server's deadline (converted at receipt against the newest server tick the client has seen, not the message's own tick), on a wall clock that keeps running while the app is suspended; at 0 both buttons disable and the banner fades out with no message
- The accept button follows Confirm Button with Spinner; a failure or 10 s with no answer replaces line 2 and the buttons with the reason (wraps up to 3 lines) and a 44dp ✕; closes after 5 s or on ✕
- Taps on the body do nothing and don't reach the world; taps outside go to the game as usual and don't dismiss it
- One at a time; a repeat of the same prompt (same sender and same deadline) changes nothing; the same sender with a new deadline restarts the timer; a different prompt while one shows replaces it (crossfade), and while the accept is waiting it ends that wait at once; a new prompt after a close waits 300 ms so it reads as new
- Server answers to the accept are routed to the banner first when they name its sender, before any other screen that uses the same message
- Animation: 180 ms slide-down 16dp + fade in; 100 ms fade out; fades only under Reduce Motion. One arrival sound, never for a repeat

**Accessibility**:
- Fixed text size (HUD layer), all lines ≥ 14sp; announced once (assertive) with who, what and the time to answer; buttons name the subject ("Accept invite from {name}")

**When to Use**: A server-initiated question with a deadline that the player may answer at any time, including in combat, on menus or while dead.

**When NOT to Use**: Information with no answer (use Toast Notification or Over-HUD Notice Card); a player-initiated confirmation (use Destructive Confirmation Overlay); anything that must block play.

---

## Gaps & Patterns Needed

The following patterns are referenced in GDDs or the HUD spec but not yet formally
defined. Add them as new screens are designed.

| Pattern Needed | Needed By | Notes |
|---|---|---|
| **Virtual Joystick** | Movement System, HUD GDD | Touch-based directional input for player movement; needs dead zone spec, visual appearance, and thumb-reach zone definition |
| ~~**Enemy Tap-to-Target**~~ | Combat, Enemy AI | **Resolved 2026-12-14** — `design/quick-specs/tap-to-target-2026-12-14.md` (touch-down selects, 44 dp minimum area, empty ground keeps the target). Selected mob: a blue ring on the ground (`design/quick-specs/selection-ring-2026-12-14.md`). Still open: selecting players. Earlier note: Tap on a world-space enemy entity to select it as the target; needs raycasting-to-UI event routing pattern. Decided 2026-12-10 (Entity Display story 008 readiness): a dead entity (`IClientEntityRegistry` `IsDead`) is not tappable; the tap selects nothing (death-and-respawn CR-DR-3) |
| ~~**Inventory Grid**~~ | Inventory System | **Resolved 2026-11-27** — `design/ux/inventory-screen.md` (5 × 4 grid of Item Slot; Target-Pick Banner for moves) |
| ~~**Equipment Slot Display**~~ | Equipment System | **Resolved 2026-11-27** — `design/ux/inventory-screen.md` (gear column of Item Slot; Stat Delta Row in the item card) |
| **Loading Screen** | Zone Instancing | Transition between zones; progress indicator; Iron Grind visual branding |
| ~~**Login / Auth Screen**~~ | Authentication | **Resolved 2026-11-27** — `design/ux/login-registration.md` (Password Field, Form Banner, Inline Field Error, Selectable Card, Blocking Progress Overlay) |
| ~~**Character Select**~~ | Authentication / Zone Instancing | **Not needed at MVP** (2026-11-27) — one character per account (`authentication.md` CR-AUTH-12); character creation is Register 2/2 of `design/ux/login-registration.md`. Revisit with multi-character support |
| **Map / Minimap** | Map/Minimap GDD (not yet authored) | In-game minimap widget; tap to expand to full map |

---

## Open Questions

| Question | Owner | Deadline |
|---|---|---|
| Does the Virtual Joystick need a fixed-position ring or a dynamic-spawn model (spawns wherever the player first touches the left zone)? | game-designer / ux-designer | Before Movement System implementation sprint |
| ~~Should Enemy Tap-to-Target use a selection ring in the game world, a highlight effect, or both?~~ **Resolved 2026-12-14** (`design/quick-specs/selection-ring-2026-12-14.md`): a ring on the ground, no highlight on the body | art-director / ux-designer | — |
| ~~Inventory Grid: drag-to-swap, or tap-to-select + tap-destination to swap?~~ **Resolved 2026-11-27** (`design/ux/inventory-screen.md`): no drag. Tap selects; the card's Move action enters a Target-Pick Banner mode and the next slot tap is the destination | ux-designer | — |
| Should Toast Notifications dismiss on tap, or always auto-dismiss? HUD GDD says no tap-to-dismiss, but future screens may differ. | ux-designer | Before first non-HUD screen spec |
