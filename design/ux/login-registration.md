# UX Spec: Login / Registration Flow

> **Status**: Approved (`/ux-review` 2026-11-27: APPROVED, 0 blocking; 6 advisories applied). Implementation gated on OQ-LR-1 (OQ-LR-2 and OQ-LR-6 resolved 2026-11-27)
> **Author**: Manuel Toscano + ux-designer
> **Last Updated**: 2026-11-27
> **Journey Phase(s)**: First launch (onboarding) and every returning session (no player journey map yet — `design/player-journey.md` missing)
> **Template**: UX Spec
> **Covers**: Login screen, two-step Registration (Account → Character, including class selection), and the Connecting / Entering-world state. Replaces the separate `login-screen.md` / `registration-screen.md` named in the Authentication GDD, and `character-creation.md` named in the Class System GDD (user decisions 2026-11-27).
> **Requirements input**: `design/gdd/authentication.md` (UI Requirements), `design/gdd/auth-wire-messages.md`, `design/gdd/class-system.md` (UI Requirements), `design/accessibility-requirements.md` (Standard tier)

---

## Purpose & Player Need

The flow has one job: to get the player into the world as quickly as possible, as themselves. A returning player arrives wanting to *be back where they left off*. A new player arrives wanting to *become someone*: an account, a name others will see, and a class they keep for good.

If this flow were missing or hard to use, the player would never reach the game, which is the worst possible failure. The Authentication GDD's fantasy ("the world remembers you") pays off when the loading clears and the character is standing where the player left them. This flow's job is to get out of the way of that moment. The returning path should cost a few taps and no reading (the username is remembered, see below), while the new-player path is where the game spends attention, on the two choices that matter (character name and class).

Secondary purpose: when something goes wrong (wrong password, server starting or unavailable, name taken), say so plainly in a way that tells the player what to do next, without leaking what the server deliberately hides (lockout state and duration, bans, whether an account exists — `authentication.md` CR-AUTH-9, UI Requirements).

**Credential memory (user decision 2026-11-27):** the client remembers the **username only**, in local storage, and prefills it on the next launch. The password is typed every launch; it is never stored on the device. Keychain storage and auto-login are post-MVP (Open Questions).

---

## Player Context on Arrival

| Arrival | When | Just before | Assumed state |
|---|---|---|---|
| First launch | After install, once | Splash | Curious, impatient, judging the game in the first 30 s; has never seen the UI; no username stored |
| Returning session | Every app launch | Splash | Routine, wants to get in now; often plays in short phone sessions; username already filled in, only the password to type |
| Sent back | After a failed zone entry, or a session that ended (evicted by a login elsewhere, disconnected with no reconnect left) | Was loading or in the world | Mildly frustrated; needs to know whether it was their fault and what to do |

Arrival is never voluntary in the menu sense: the game always sends the player here, because there is no logout / main-menu screen at MVP.

*Provisional: no player journey map exists (`design/player-journey.md`), so these states are assumptions to check against one later.*

---

## Navigation Position

This flow is the root of the client. Nothing in the game is reachable without passing through it:

`App launch → Splash → Login ⇄ Register: Account (1/2) → Register: Character (2/2) → Connecting → World (HUD)`

- **Login** is the only top-level destination. Every entry into the flow lands on it.
- **Registration** (two steps) is reachable only from Login.
- **Connecting** is a state of this flow, not a separate screen. It covers the login request (including the `ServerStarting` retries inside `AuthClient`), the zone transport connection and the first zone snapshot, and hands off to the world when `ClientZoneSession.Entered` fires (`design/ux/hud.md` takes over). Zone-to-zone loading is a different surface (the **Loading Screen** pattern gap, Zone Instancing) and is not covered here.

---

## Entry & Exit Points

| Entry Source | Trigger | Player carries this context |
|---|---|---|
| App launch | Splash finishes | Stored username (none on first launch) |
| Failed world entry | `ClientZoneSession.EntryFailed` (`ZoneFull`, `ConnectTimeout`, `ClosedBeforeAck`, `SnapshotTooLarge`, `SnapshotTimeout`) | Username kept; password field cleared; error banner for the reason (States & Variants) |
| Session ended in the world | `ClientZoneSession.SessionEnded` with no reconnect left: evicted by a login elsewhere, `ZoneClosed`, `ServerShutdown`, `AdminKick`, reconnect token rejected | Same, with a "You were disconnected" banner. A ghost death needs no special case here: whichever way the player comes back (reconnect or fresh login), the ghost-death card explains it after the next world load, driven by the session-start flag `wasKilledWhileDisconnected` (`design/ux/death-overlay.md`, OQ-DO-2; cross-reference revised 2026-11-27) |

| Exit Destination | Trigger | Notes |
|---|---|---|
| Register: Account (1/2) | Tap "Create account" on Login | Login fields stay as they are |
| Login (from Register 1/2) | Tap Back | Registration entries are kept in memory for this app run; both password fields are cleared |
| Register: Account (from 2/2) | Tap Back | Step 2 entries (class, name) are kept |
| Connecting (from Register 2/2) | `Register` returns `success:true` | **Auto-login** (user decision 2026-11-27): the client immediately sends `Login` with the username and password just entered. The gateway contract is unchanged (two calls; registration issues no token, CR-AUTH-8 step 6). On a Login failure after a successful Register, the player lands on Login with the username filled in and an "Account created — please log in" banner |
| Connecting (from Login) | Tap "Log in" with both fields valid | — |
| World (HUD) | `ClientZoneSession.Entered` | **One-way.** The username is written to local storage on login **success** only (a mistyped username is never remembered) |
| Login (from Connecting) | Any failure (Login error, transport failure, `EntryFailed`) | Banner explains it; password cleared |
| Login (from Connecting) | Tap **Cancel**, shown only while the "Server starting…" status is visible (user decision 2026-11-27) | No cancel during the hash and admission (about 0.3–2 s) or the zone connect. Cancel stops the retry loop and ignores any late answer. An aborted request counts no failure on the gateway (CR-AUTH-9 "Abandoned auth"). **Needs a cancel call on `AuthClient`, which does not exist yet** (Data Requirements) |

The only irreversible step in the flow is **Register**: it creates the account and the permanent class choice in one call (CR-AUTH-8). This is why Register: Character (2/2) carries the permanent-choice framing.

---

## Layout Specification

### Information Hierarchy

Most important first, per surface:

| # | Login | Register 1/2: Account | Register 2/2: Character |
|---|---|---|---|
| 1 | Username + Password fields | Username, Password, Confirm fields | Class cards (Warrior / Healer): name, role, one-line pitch |
| 2 | **Log in** button | **Next** button | Character name field |
| 3 | Status / error banner (only when there is one) | Inline per-field errors | **Create character** button + "Your class is permanent" note |
| 4 | "Create account" link | Note: the username is private, never shown to other players | Note: this is the name other players see |
| 5 | Game title / brand | Step indicator 1/2, Back | Step indicator 2/2, Back |
| 6 | Build / version string (small, corner) | — | — |

The brand ranks low on purpose: a returning player looks at the password field first, every time.

### Layout Zones

**Layout rule — keyboard-safe top band (user decision 2026-11-27).** In landscape the iOS keyboard covers the bottom ~55% of the screen (about 150–185pt remain above it, depending on the iPhone). Every text field and the primary button of each surface sit in the top band of the safe area and are never under the keyboard, so nothing moves when the keyboard rises. Primary buttons sit **beside** the fields, not below them. Each surface has at most **two field rows**, so Register 1/2 puts Password and Confirm side by side on one row. The client sets `TouchScreenKeyboard.hideInput = true` so the iOS input bar above the keyboard does not take another ~44pt (verify against Unity 6.3 UI Toolkit `TextField` on device — Open Questions). The **Keyboard-Slide Layout Shift** pattern is not used here.

Every surface's root is a **Safe Area Container**.

| Zone | Position | Login | Register 1/2 | Register 2/2 |
|---|---|---|---|---|
| **Z1 Header** | Top strip, ~28pt | Title "IRON GRIND" left; status banner right | Back (left); "Create account · Step 1 of 2" | Back (left); "Your character · Step 2 of 2"; status banner right (server errors only) |
| **Z2 Input band** | Under Z1; top ~45% of the safe area; never under the keyboard | Username row, Password row; **Log in** to the right | Username row + private-name note; Password ∣ Confirm row; **Next** to the right | Character name row + "others see this" note; **Create character** to the right |
| **Z3 Content** | Lower ~45%; may be covered while typing | Empty (background art) | Empty | Two class cards side by side, full width; permanent-class note under them |
| **Z4 Footer** | Bottom strip | "Create account ›" left; version label right | — | — |

On Register 2/2 the class cards rank first but live in Z3. That is deliberate: they are tapped, not typed, so it does not matter that the keyboard covers them while the player types the name.

### Component Inventory

| Component | Surface | Type / content | Interactive | Pattern |
|---|---|---|---|---|
| Username field | Login, Reg 1 | Text input; ASCII keyboard, autocorrect and auto-capitalize off; max `USERNAME_MAX_LENGTH` (24); characters outside `[A-Za-z0-9_]` are not accepted as typed. Lowercased on submit (CR-AUTH-7), shown as typed. Login: prefilled with the remembered username | Yes | Input Field with Validation (adapted: one length limit + charset filter, no byte limit, no counter) |
| Password field | Login, Reg 1 | Masked input; max `PASSWORD_MAX_LENGTH` (72); sent as entered, never trimmed (CR-AUTH-6); 44pt show/hide eye toggle, masked again every time the surface opens (user decision 2026-11-27) | Yes | **New: Password Field** |
| Confirm password field | Reg 1 | Same as Password Field; must match Password before Next is enabled — mismatched passwords are never sent (Authentication UI Requirements) | Yes | Password Field |
| Character name field | Reg 2 | Text input; `[A-Za-z0-9_]` filtered as typed, case kept; max `CHARACTER_NAME_MAX_LENGTH` (16); live `N/16` counter | Yes | Input Field with Validation + Character Counter |
| Log in button | Login | Primary chamfered CTA, ≥44pt; enabled only when both fields pass the local checks; on tap opens the Connecting overlay | Yes | Confirm Button with Spinner (re-enable trigger: return to Login) |
| Next button | Reg 1 | Primary CTA, ≥44pt; enabled only when all three fields pass the local checks; no network call | Yes | — |
| Create character button | Reg 2 | Primary CTA, ≥44pt; enabled only when a class is selected and the name passes the local checks; sends Register | Yes | Confirm Button with Spinner |
| Status banner | Login; Reg 2 (server errors) | One-line message strip with an icon and a tone (error / info); hidden when there is no message | No | **New: Form Banner** |
| Inline field error | Reg 1, Reg 2 | Small text + error icon under its field | No | **New: Inline Field Error** |
| Class card (one per class) | Reg 2 | One card per `ClassType` enum value for which `IClassRegistry.TryGetClass` returns true, in enum order, laid out in a single row across Z3 (two at MVP: Warrior, Healer; the row fits up to 3 at the smallest iPhone, more scroll horizontally). Name, role label and pitch come from the String Table (`class.<type>.name` / `.role` / `.pitch`); a class with no string-table entry shows its `ClassType` enum name and no role or pitch. If no class passes, no cards show, Create character stays disabled and the banner shows `err.server_unavailable`. Selectable chamfered card: role icon, class name, role label, one-line pitch; exactly one selected, **none preselected**; selected state = border + check mark | Yes | **New: Selectable Card** |
| Permanent-class note | Reg 2 | "Choose carefully. Your class is permanent." Secondary text, always visible | No | — |
| Private-name note | Reg 1 | "Private. Other players never see it." | No | — |
| Visible-name note | Reg 2 | "Other players see this name." | No | — |
| Step indicator | Reg 1, Reg 2 | Text "Step N of 2" | No | — |
| Back button | Reg 1, Reg 2 | Text button, ≥44pt touch target | Yes | — |
| Create account link | Login | Text button, ≥44pt touch target | Yes | — |
| Connecting overlay | Over any surface | Dims and blocks the surface; spinner, status line ("Logging in…", "Server starting…", "Entering world…"), retry line during `ServerStarting`; Cancel button only during `ServerStarting` | Cancel only | **New: Blocking Progress Overlay** |
| Version label | Login | Build version, 12pt secondary text | No | — |

New patterns introduced here (to add to `design/ux/interaction-patterns.md`): Password Field, Form Banner, Inline Field Error, Selectable Card, Blocking Progress Overlay. This spec also fills the library gap **Login / Auth Screen**. The gap **Character Select** is not needed at MVP (one character per account, CR-AUTH-12).

### ASCII Wireframe

iPhone landscape, inside the safe area. Copy as in the String Table.

```
LOGIN
┌──────────────────────────────────────────────────────────────┐
│ IRON GRIND                    ⚠ Invalid username or password. │ Z1
│ Username  [ alice_____________ ]          ┌───────────────┐  │ Z2
│ Password  [ ••••••••__________ ][👁]       │    LOG IN     │  │
│                                           └───────────────┘  │
│                                                              │ Z3 (art)
│ Create account ›                                       v0.1  │ Z4
└──────────────────────────────────────────────────────────────┘

REGISTER 1/2 — ACCOUNT
┌──────────────────────────────────────────────────────────────┐
│ ‹ Back      Create account · Step 1 of 2                     │ Z1
│ Username  [ __________________ ]  Private. Other players     │ Z2
│                                   never see it.              │
│ Password [ ••••••___ ][👁]  Confirm [ ••••••___ ][👁]  [ NEXT ] │
│          ⚠ At least 8 characters  ⚠ Passwords don't match    │
└──────────────────────────────────────────────────────────────┘

REGISTER 2/2 — CHARACTER
┌──────────────────────────────────────────────────────────────┐
│ ‹ Back      Your character · Step 2 of 2                     │ Z1
│ Name      [ Gorrak____________ ]  6/16  ┌──────────────────┐ │ Z2
│           Other players see this        │ CREATE CHARACTER │ │
│           name.                         └──────────────────┘ │
│ ┌─────────────────────────┐   ┌─────────────────────────┐    │ Z3
│ │ ⚔ WARRIOR          [✓]  │   │ ✚ HEALER                │    │
│ │ Tank · Damage           │   │ Support                 │    │
│ │ Leads the charge and    │   │ Keeps the party         │    │
│ │ takes the hits.         │   │ standing.               │    │
│ └─────────────────────────┘   └─────────────────────────┘    │
│          Choose carefully. Your class is permanent.          │
└──────────────────────────────────────────────────────────────┘

CONNECTING (overlay over the current surface; surface dimmed and blocked)
┌──────────────────────────────────────────────────────────────┐
│                       ◐  Server starting…                    │
│                      Retrying (3 of 8)                       │
│                        [   CANCEL   ]                        │
└──────────────────────────────────────────────────────────────┘
```

---

## States & Variants

Strings below are the final English copy (writer pass 2026-11-27); the String Table section is the source, with keys.

### Surface states

| State / Variant | Trigger | What changes |
|---|---|---|
| Login — first launch (empty) | No stored username | Both fields empty; **nothing focused**, so the keyboard stays down and "Create account ›" stays visible to a new player |
| Login — returning | Stored username | Username prefilled; **password field focused, keyboard up**. Fast path: type the password, tap Log in |
| Login — sent back | Entry from a failed world entry or an ended session | As returning, plus an error banner with the reason (tables below) |
| Login — account created | Auto-login failed right after a successful Register | Username filled in; info banner "Account created. Please log in." |
| Register 1/2 — default | Tap "Create account" | Fields empty on first visit; kept for the app run on later visits (passwords cleared) |
| Register 2/2 — default | Tap Next | No class selected (no preselection); name empty or kept |
| Register 2/2 — submitting | Tap Create character | Button spinner; surface locked |
| Connecting — logging in | Tap Log in, or auto-login after Register | Overlay "Logging in…"; no Cancel |
| Connecting — server starting | A `ServerStarting` answer (`auth-wire-messages.md`) | "Server starting…" + "Retrying (N of 8)" (`LOGIN_SERVER_STARTING_MAX_RETRIES`); **Cancel** shown |
| Connecting — entering world | `LoginResponse.success`, then zone connect + snapshot | "Entering world…"; no Cancel; hands off to the world on `ClientZoneSession.Entered` |
| App backgrounded during Connecting or Register 2/2 — submitting | iOS suspends the app with a request in flight | Nothing is retried on resume. Whatever the request returns, or its timeout (`LOGIN_HTTP_TIMEOUT_SECONDS`), follows the normal error tables below. **Register exception:** if a Register sent before the suspend comes back `UsernameTaken` after the resume, the account may have been created by that very request with the answer lost; the client goes to Login with the username filled in and the "Account created. Please log in." info banner instead of the Reg 1 inline error. Accepted risk: if the name was in fact taken by someone else, the login fails with "Invalid username or password." and the player registers again |

### Login and world-entry errors → Login banner

The password field is cleared on every failure; the username is kept.

| Cause | Banner message |
|---|---|
| `AuthFailureReason.InvalidCredentials` (consecutive failures 1–4 in this app run) | "Invalid username or password." |
| `InvalidCredentials`, 5th consecutive failure or later in this app run | "Invalid username or password. Please try again later." |
| `AuthFailureReason.ServerError`, non-200, transport error, or `LOGIN_HTTP_TIMEOUT_SECONDS` (20 s) elapsed | "The server is unavailable. Please try again." |
| `ServerStarting` retries exhausted | "The server is unavailable. Please try again." |
| `EntryFailed: ZoneFull` with `JoinRejectedReason.ZoneFull` | "The world is full. Please try again soon." |
| `EntryFailed: ZoneFull` with `LoadCharacterFailed`, `ZoneDoesNotExist` or `Other` | "Your character couldn't be loaded. Please try again." |
| `EntryFailed`: `ConnectTimeout`, `ClosedBeforeAck`, `SnapshotTooLarge`, `SnapshotTimeout` | "Couldn't connect to the world. Please try again." |
| `SessionEnded` in the world, no reconnect left (not `GhostDeath`) | "You were disconnected. Please log in again." (A specific reason — logged in elsewhere, server restarting, kicked — needs `SessionEnded` to carry one; Data Requirements, Open Questions) |

**Repeated failures (user decision 2026-11-27):** the client counts consecutive `InvalidCredentials` answers in memory for the current app run (reset on any successful login and on app restart). From the 5th (`LOGIN_FAILURE_LIMIT`), the banner adds "Please try again later." There is no timer and no disabled button. This is a local count only: the client infers nothing about server lockout state from responses or timing, as `authentication.md` UI Requirements requires, and the count is the same whether the account is locked, banned, unknown, or the password is wrong.

### Registration: local checks and server codes

The charset and maximum length of every field are enforced as the player types, so "invalid characters" and "too long" cannot occur from local input. The other local checks keep Next / Create character disabled and show the inline message once the field loses focus. Server codes the local checks should make unreachable are still mapped.

| Local check or `RegistrationError` | Where it shows | Message |
|---|---|---|
| Username shorter than `USERNAME_MIN_LENGTH` (3) — local | Reg 1, inline under Username | "At least 3 characters." |
| Password shorter than `PASSWORD_MIN_LENGTH` (8) — local | Reg 1, inline | "At least 8 characters." |
| Confirm ≠ Password — local | Reg 1, inline under Confirm | "Passwords don't match." |
| Character name shorter than `CHARACTER_NAME_MIN_LENGTH` (3) — local | Reg 2, inline | "At least 3 characters." |
| Character name equals the username ignoring case — local, and `CharacterNameMatchesUsername` | Reg 2, inline | "Your character name can't be your username." |
| `UsernameTaken` | **Return to Reg 1**, inline under Username; Reg 2 entries kept | "That username is taken." |
| `UsernameTooShort` / `UsernameTooLong` / `UsernameInvalidChars` (unreachable) | Return to Reg 1, inline under Username | "Use 3–24 letters, numbers or _." |
| `PasswordTooShort` / `PasswordTooLong` (unreachable) | Return to Reg 1, inline under Password | "Use 8–72 characters." |
| `CharacterNameTaken` | Reg 2, inline | "That name is taken. Try another." |
| `CharacterNameTooShort` / `CharacterNameTooLong` / `CharacterNameInvalidChars` (unreachable) | Reg 2, inline | "Use 3–16 letters, numbers or _." |
| `ClassInvalid` | Reg 2 banner; class selection cleared | "That class isn't available. Please choose again." |
| `ServerError`, non-200, transport error, timeout | Reg 2 banner; all entries kept | "The server is unavailable. Please try again." |

Range strings are built from the tuning constants (`USERNAME_*`, `PASSWORD_*`, `CHARACTER_NAME_*`), never hardcoded.

### Platform and display variants

| Variant | What changes |
|---|---|
| iPhone, smallest supported landscape height | Reference layout; the two-field-row rule exists for it |
| iPad | Same layout, centered, with a maximum content width; nothing else changes |
| Android (later release) | System Back acts as the Back button on Register 1/2 and 2/2; on Login and during Connecting it does nothing |
| Menu text scale 125% / 150% | See Accessibility; the layout must keep the two-row rule at 150% |

---

## Interaction Map

Input: touch only (technical preferences). No gamepad, no hardware keyboard support required; the soft keyboard's Return key is mapped where noted. Every tappable element has a touch target of at least 44×44pt.

| Component | Action | Immediate feedback | Outcome |
|---|---|---|---|
| Username field | Tap | Focus ring; ASCII keyboard, autocorrect and auto-capitalize off, Return labelled "Next" | Keyboard up |
| Username field | Return | — | Focus moves to Password |
| Password field | Tap | Focus ring; secure keyboard, Return labelled "Go" | Keyboard up |
| Password field | Return | Same as tapping Log in | Log in if enabled; otherwise nothing |
| Eye toggle | Tap | Icon swaps; accessible label flips "Show password" / "Hide password" | Mask toggles; keyboard and focus stay on the field |
| Log in | Tap (enabled) | Button flashes UI Interactive Active (`#6AB8F7`), then spinner | Username lowercased (CR-AUTH-7); Connecting overlay; `AuthClient.Login` (credential path, zero token) |
| Log in | Tap (disabled) | None | Nothing (40% opacity already signals it) |
| Create account › | Tap | Flash | Register 1/2 |
| Anywhere outside a field | Tap | — | Keyboard dismissed |
| Register 1/2 fields | Return | — | Username → Password → Confirm; Confirm's Return ("Next") runs Next if enabled |
| Next | Tap (enabled) | Flash | Register 2/2 (no network call) |
| Back | Tap | Flash | Previous surface; entries kept as in Entry & Exit Points |
| Class card | Tap | Border + check mark; light haptic (iOS light impact) | Selects that class, deselects the other; tapping the selected card again does nothing |
| Character name field | Return ("Done") | — | Dismisses the keyboard only. **It never submits**: Register is irreversible and needs a deliberate button tap |
| Create character | Tap (enabled) | Flash | Opens the **class confirmation overlay** (below) |
| Confirmation — Create | Tap | Overlay closes; Create character button shows its spinner | `AuthClient.Register(username, password, characterName, classType)`; on success, auto-login (Entry & Exit Points) |
| Confirmation — Go back | Tap | Overlay closes | Back on Register 2/2, entries unchanged; nothing sent |
| Cancel (Connecting overlay) | Tap (visible only during `ServerStarting`) | Flash | Retry loop stopped, in-flight request aborted, any late answer ignored; back to Login with no banner |
| Status banner, inline errors | — | Not interactive | A banner clears when any field is edited or a submit starts; an inline error clears when its field becomes valid |

**Class confirmation overlay (user decision 2026-11-27).** The Class System's "confirmation moment" (`class-system.md` UX flag). Uses the existing **Destructive Confirmation Overlay** pattern as specified there (backdrop, centered card, fade + scale-in 200 ms, no timeout; a backdrop tap or the Android back gesture counts as Go back; on open, focus moves to Go back and the overlay is announced "Confirmation required: create [name], [class]"). Card content: "Create **[name]**, **[class]**?" and "Your class can't be changed later.", a primary **Create** button and a secondary **Go back** button (both ≥44pt). **Deliberate deviation:** the pattern's Cancel is labelled "Go back" here, because the player returns to edit their choices rather than abandon an action. It appears once per account, at the only permanent choice in the flow.

---

## Events Fired

No analytics system exists at MVP (no analytics GDD), so this flow fires **no analytics events**. That is a deliberate gap, to revisit when an analytics GDD exists (funnel: launch → register step 1 → step 2 → created → entered world). The flow's game and network effects:

| Player action | Event / call | Payload | Persistent state |
|---|---|---|---|
| Log in (and auto-login) | `POST /v1/login` — `ConnectionRequest` (`auth-wire-messages.md`) | username (lowercased), password as entered, zero `tokenField` | **Server**: `loginFailureCount` advanced, or reset on success (CR-AUTH-9) |
| World entered after login | Local storage write | username (lowercased) | **Device**: remembered username only; never the password or token |
| Confirmation — Create | `POST /v1/register` — `RegistrationRequest` | username (lowercased), password, characterName (case kept), classType | **Server, irreversible**: account + character stub in one transaction (CR-AUTH-8) |
| Cancel during `ServerStarting` | Abort the in-flight request; stop the retry loop | — | None: an aborted request changes nothing on the gateway (CR-AUTH-9 "Abandoned auth") |
| All other actions | none | — | — |

The password and token are never logged, stored, or put in any event (`AuthClient` already never logs them).

---

## Transitions & Animations

All durations are tuning values for the UI implementation, not gameplay constants. The Reduce Motion column applies when the motion reduction setting is on (`design/accessibility-requirements.md`: fades instead of slides, no shake, no looping menu animation).

| Transition | Default | Reduce Motion |
|---|---|---|
| Splash → Login | Fade in, 300 ms | Same |
| Login → Register 1/2 → Register 2/2 | Slide left, 250 ms (Back slides right) | Crossfade, 150 ms |
| Connecting overlay in / out | Fade, 150 ms; spinner rotates | Same (the spinner shows status; it is not decoration) |
| Connecting → World | Fade to dark, 300 ms; the world fades in (HUD takes over) | Same |
| Class confirmation overlay in / out | Per Destructive Confirmation Overlay: fade + scale-in, 200 ms; reverses on dismiss | Fade only, 200 ms, no scale |
| `InvalidCredentials` | **Shake Feedback** on the password field + banner fade-in, 150 ms | Banner only, no shake |
| Inline error appears | Fade, 150 ms | Instant |
| Class card selected | Border color change, 100 ms + scale pop to 1.03 and back | Border color only |
| Background art | Static; no looping animation on any surface | Same |

---

## Data Requirements

The UI owns no game state. Its only writes are the remembered username (device) and the two gateway calls (login, register). How the data reaches the UI is an implementation decision; this table says what the UI needs.

| Data | Source / owner | Read / Write | Notes |
|---|---|---|---|
| Remembered username | Client local storage (`PlayerPrefs`; not a secret) | Read at launch; write on world entry | Lowercased. Never the password or the session token |
| Login result | `AuthClient.Login` → `LoginResponse` (`src/Client/Auth/AuthClient.cs`) | Read | Exists |
| `ServerStarting` progress (attempt N of `LOGIN_SERVER_STARTING_MAX_RETRIES`) | `AuthClient.Login` `onServerStarting` callback | Read | **Gap 1:** `ClientZoneSession.Begin` logs in through `AuthClientLoginService`, which passes `null` for that callback, so the UI never hears about retries. Needs a progress event on the session or the login service |
| Cancel | `AuthClient` | Write | **Gap 2:** there is no cancel API. Needs one that stops the retry loop, aborts the in-flight post, and guarantees `onDone` is not called after a cancel |
| World-entry failure reason | `ClientZoneSession.EntryFailed` (`ZoneEntryFailureReason`) + `ClientZoneSession.ZoneFullReason` (`JoinRejectedReason`) | Read | Exists |
| Session-ended reason | `ClientZoneSession.SessionEnded` | Read | **Gap 3 (non-blocking):** no reason is carried, so the banner is generic ("You were disconnected. Please log in again."). Open Questions |
| Registration result | `AuthClient.Register` → `RegistrationResult` (`RegistrationError`) | Read | Exists |
| Class list | `ClassType` enum values, each checked with `IClassRegistry.TryGetClass` (`src/Foundation/LevelingSystem/`) | Read | Exists. **User decision 2026-11-27:** `IClassRegistry` has no `GetAllClassTypes()`, and `ClassDefinition` has no `DisplayName` or `ArchetypeRole` (the Class System GDD UI Requirements table lists them, but the code does not have them), so the UI does not use them |
| Class name, role label, role icon, pitch line | UI String Table, keyed by `ClassType` (`class.<type>.name` / `.role` / `.pitch`); role icon mapped from `ClassType` in the UI | Read | Display data stays out of game logic (Class System); no Class System code change |
| Field limits: `USERNAME_MIN/MAX_LENGTH`, `PASSWORD_MIN/MAX_LENGTH`, `CHARACTER_NAME_MIN/MAX_LENGTH` | **New client config asset**; values must match the gateway's `AuthOptions` (`gateway/IronGrind.Gateway/Config/AuthOptions.cs`) | Read | Data-driven, never hardcoded. A mismatch fails safely: the server's codes are all mapped (States & Variants) |
| `LOGIN_FAILURE_LIMIT` (for the "try again later" count) | Same client config asset (copy of the gateway knob, `authentication.md` CR-AUTH-10) | Read | Display only; never used to infer server state |
| Build version | `Application.version` | Read | — |

Gaps 1 and 2 are small client changes for the login presentation epic (user decision 2026-11-27). Gap 3 is optional.

---

## Accessibility

Tier: **Standard** (`design/accessibility-requirements.md`, committed).

| Requirement | How this flow meets it |
|---|---|
| Touch targets ≥ 44×44pt (Apple HIG, mandatory) | Every interactive element: fields, eye toggles, primary buttons, Back, "Create account ›" (invisible padding around the text), class cards, Cancel, confirmation buttons |
| Touch target spacing ≥ 8pt (`accessibility-requirements.md`, Motor) | At least 8pt between the touch areas of any two adjacent interactive elements, including each field and its eye toggle. The tightest row is Register 1/2 (Password, eye, Confirm, eye, Next on one line): if the row cannot keep 8pt gaps at the smallest iPhone or at 150% text scale, the fields shrink first, never the gaps or the 44pt targets |
| Minimum text size (menus: 16pt body) | Field text, field labels, buttons and banner: 16pt. Notes and inline errors: 14pt. Version label: 12pt (non-essential information) |
| Text size adjustment (menu scale 100% / 125% / 150%) | The two-field-row rule holds at 150% on the smallest supported iPhone. At 150% the side notes (private name, visible name) move from beside their field into Z3, and inline errors may wrap to two lines. Nothing truncates. The setting is stored on the device, so it applies to this flow from the next launch; a first launch uses 100% |
| Text contrast ≥ 4.5:1 (body), 3:1 (large) | Primary Text `#E8E6DF` on Panel Dark `#1A1C1F` ≈ 14:1. **Danger Alert `#E84040` on Panel Dark ≈ 4.3:1 fails for 14pt regular text**, so error *text* uses Primary Text; red is used only for the error icon and the field border |
| No color-only information | Error = icon + text + red border; selected class = check mark + border; disabled button = 40% opacity *and* no response |
| Motion reduction | Reduce Motion column in Transitions & Animations: crossfades instead of slides, no shake, no scale pop; no looping menu animation on any surface |
| No time pressure | Banners never auto-dismiss; nothing in the flow is timed for the player; the `ServerStarting` wait is the system's, and Cancel is offered |
| Safe areas | Every surface's root is a Safe Area Container |
| Screen reader (VoiceOver for menus — deferred post-launch) | Not implemented at MVP, but every element gets an accessible label and a defined focus order now, so the later bridge needs no redesign. Focus order — Login: Username → Password → Show password → Log in → Create account. Register 1/2: Back → Username → Password → Show password → Confirm → Show password → Next. Register 2/2: Back → Name → Warrior card → Healer card → Create character. Card label example (`card.a11y.selected`): "Warrior, Tank · Damage, selected". The confirmation overlay is announced with `confirm.a11y`. Banner and inline errors are announced when they appear |

---

## Localization Considerations

- Every player-facing string comes from the string table, including all error messages, notes and the class pitch lines. Nothing is hardcoded. Ranges and counts are format strings with placeholders ("Step {0} of {1}", "Retrying ({0} of {1})", "Use {0}–{1} letters, numbers or _."), filled from the tuning constants. Keys and final English copy: String Table, below.
- Layout-critical elements under a 40% text expansion (**HIGH PRIORITY** for the localization lead):

| Element | English budget | Rule |
|---|---|---|
| Field label column ("Username", "Password", "Confirm", "Name") | Longest English label: 8 characters | Column width is set by the longest label in the active locale ("Benutzername" is +50%); the field shrinks to make room, down to 50% of the band width |
| Primary buttons ("LOG IN", "NEXT", "CREATE CHARACTER") | ≤ 16 characters | May grow into the right column or wrap to two lines; never truncate |
| Status banner messages | ≤ 60 characters (longest today: "Invalid username or password. Please try again later.", 54) | May wrap to two lines; Z1 grows to fit |
| Class pitch line | ≤ 40 characters | Wraps to two lines inside the card |
| Inline errors and notes | ≤ 45 characters | May wrap to two lines |

- **Names are ASCII-only** (`authentication.md` CR-AUTH-7, CR-AUTH-13): players in non-Latin locales cannot use their own script for the username or the character name. This is a known product limit at MVP (Open Questions). The keyboard type for those fields is ASCII-capable.
- Right-to-left layouts are not targeted at MVP. Numbers here are small integers; no locale-specific number, date or currency formatting.

### String Table

Final English copy (writer pass, OQ-LR-6, approved 2026-11-27). This table is the source for every player-facing string in the flow; the rest of the spec quotes it. Terminology: **username** is the private login name (never "login name"); **character name** is the name other players see. `{n}` placeholders are filled from the tuning constants or the data named in the Notes column. "IRON GRIND" is the title treatment (art, not a string).

| Key | English | Notes |
|---|---|---|
| `login.username.label` | Username | Also Reg 1 |
| `login.password.label` | Password | Also Reg 1 |
| `login.submit` | LOG IN | |
| `login.create_account` | Create account › | |
| `login.version` | v{0} | `Application.version` |
| `field.password.show` | Show password | Accessible label of the eye toggle |
| `field.password.hide` | Hide password | Accessible label of the eye toggle |
| `reg.back` | ‹ Back | Reg 1, Reg 2 |
| `reg1.header` | Create account · Step {0} of {1} | 1, 2 |
| `reg1.confirm.label` | Confirm | |
| `reg1.username.note` | Private. Other players never see it. | |
| `reg1.next` | NEXT | |
| `reg2.header` | Your character · Step {0} of {1} | 2, 2 |
| `reg2.name.label` | Name | |
| `reg2.name.note` | Other players see this name. | |
| `reg2.counter` | {0}/{1} | Length, `CHARACTER_NAME_MAX_LENGTH` |
| `reg2.class_note` | Choose carefully. Your class is permanent. | |
| `reg2.submit` | CREATE CHARACTER | |
| `class.warrior.name` | Warrior | |
| `class.warrior.role` | Tank · Damage | |
| `class.warrior.pitch` | Leads the charge and takes the hits. | |
| `class.healer.name` | Healer | |
| `class.healer.role` | Support | |
| `class.healer.pitch` | Keeps the party standing. | |
| `card.a11y.selected` | {0}, {1}, selected | Class name, role |
| `card.a11y.unselected` | {0}, {1}, not selected | Class name, role |
| `confirm.title` | Create {0}, {1}? | Character name, class name |
| `confirm.body` | Your class can't be changed later. | |
| `confirm.create` | CREATE | |
| `confirm.back` | GO BACK | |
| `confirm.a11y` | Confirmation required: create {0}, {1} | Character name, class name |
| `connect.logging_in` | Logging in… | |
| `connect.server_starting` | Server starting… | |
| `connect.retry` | Retrying ({0} of {1}) | Attempt, `LOGIN_SERVER_STARTING_MAX_RETRIES` |
| `connect.entering` | Entering world… | |
| `connect.cancel` | CANCEL | |
| `err.invalid_credentials` | Invalid username or password. | Failures 1 to `LOGIN_FAILURE_LIMIT` − 1 |
| `err.invalid_credentials_later` | Invalid username or password. Please try again later. | From `LOGIN_FAILURE_LIMIT` |
| `err.server_unavailable` | The server is unavailable. Please try again. | Login and Reg 2 banners; empty class list |
| `err.zone_full` | The world is full. Please try again soon. | |
| `err.character_load` | Your character couldn't be loaded. Please try again. | |
| `err.world_unreachable` | Couldn't connect to the world. Please try again. | |
| `info.disconnected` | You were disconnected. Please log in again. | |
| `info.account_created` | Account created. Please log in. | |
| `inline.min_length` | At least {0} characters. | `*_MIN_LENGTH` of the field |
| `inline.password_mismatch` | Passwords don't match. | |
| `inline.name_is_username` | Your character name can't be your username. | |
| `inline.username_taken` | That username is taken. | |
| `inline.name_taken` | That name is taken. Try another. | |
| `inline.charset_range` | Use {0}–{1} letters, numbers or _. | Username or character name limits |
| `inline.password_range` | Use {0}–{1} characters. | `PASSWORD_MIN/MAX_LENGTH` |
| `banner.class_invalid` | That class isn't available. Please choose again. | |

All strings are within the budgets above: banners ≤ 60 characters (longest 54), notes and inline errors ≤ 45 (longest 43), class pitches ≤ 40 (longest 36).

---

## Acceptance Criteria

Each criterion can be checked by a tester using only this spec.

**Performance**
- [ ] **AC-LR-01**: Login is visible and interactive within 1 s of the splash ending (iPhone 12 or newer, release build).
- [ ] **AC-LR-02**: Tapping Log in, Next, Create character or a class card gives visible feedback within 100 ms (the next frame at 60 fps).

**Navigation**
- [ ] **AC-LR-03**: Login → Create account → Next → Back → Back returns to Login. Registration entries are kept, and both password fields are empty.
- [ ] **AC-LR-04**: With a stored username, a cold launch shows it prefilled, with the password field focused and the keyboard up. On a first launch (no stored username) the fields are empty, nothing is focused and the keyboard is down.
- [ ] **AC-LR-05**: A successful login reaches the world without further input. The username is stored only after the world is entered. A failed login with a different username does not replace the stored one.
- [ ] **AC-LR-06**: A successful registration (after the confirmation) reaches the world without retyping anything (auto-login).

**Layout**
- [ ] **AC-LR-07**: On the smallest supported iPhone in landscape, with the keyboard up, every text field and the primary button of each surface (Login, Register 1/2, Register 2/2) are fully visible, at 100% and at 150% menu text scale.
- [ ] **AC-LR-08**: On a notched or Dynamic Island iPhone, in both landscape orientations, no interactive element lies outside the safe area.

**Errors and states**
- [ ] **AC-LR-09**: A wrong password shows "Invalid username or password." and clears the password field. On the 5th consecutive failure in the same app run, the banner reads "Invalid username or password. Please try again later." An unknown username shows exactly the same text as a wrong password.
- [ ] **AC-LR-10**: With the gateway stopped, Log in shows "The server is unavailable. Please try again." within 20 s of the tap.
- [ ] **AC-LR-11**: With the gateway answering `ServerStarting`, the overlay shows "Server starting…" with the attempt number and a Cancel button. Cancel returns to Login with no banner. No Cancel button is visible in the "Logging in…" or "Entering world…" states.
- [ ] **AC-LR-12**: Registering a username that already exists returns to Register 1/2 with "That username is taken." under Username, and the Register 2/2 entries (class, name) are kept. Registering a character name that already exists shows "That name is taken. Try another." on Register 2/2.
- [ ] **AC-LR-13**: Next stays disabled while the password is shorter than 8 characters or the two passwords differ. Characters outside `[A-Za-z0-9_]` cannot be typed into Username or Character name, and no character past the field's maximum length is accepted.
- [ ] **AC-LR-14**: Return in the Character name field never sends a registration. Create character always opens the class confirmation, and Go back on it sends nothing.

**Accessibility**
- [ ] **AC-LR-15**: Every interactive element on every surface measures at least 44×44pt, and the touch areas of any two adjacent interactive elements are at least 8pt apart, on the smallest supported iPhone at 100% and 150% menu text scale (debug bounds overlay or measurement on a screenshot).
- [ ] **AC-LR-16**: With Reduce Motion on, surface changes crossfade, a wrong password does not shake the field, and selecting a class card does not scale it.
- [ ] **AC-LR-17**: Inline error and banner text measure at least 4.5:1 contrast against the panel background. In a greyscale screenshot, every error and the selected class card can still be identified.

---

## Open Questions

| # | Question | Owner | Blocking? |
|---|---|---|---|
| OQ-LR-1 | Does `TouchScreenKeyboard.hideInput = true` hide the iOS input bar for UI Toolkit `TextField` in Unity 6.3, including secure (password) fields? If it does not, the keyboard-safe band loses about 44pt and the layout must be rechecked | ui-programmer (device check) | **Yes** — before the implementation story |
| OQ-LR-2 | ~~Framework: confirm in ADR-005 that menu screens (this flow) also use UI Toolkit~~ **Resolved 2026-11-27**: ADR-005 "Scope Note — menu screens" puts all screen-space menus on UI Toolkit, one `UIDocument` per screen; menu `PanelSettings` decided in the first menu implementation story | technical-director | Resolved |
| OQ-LR-3 | Should `ClientZoneSession.SessionEnded` carry a reason (logged in elsewhere, server restarting, kicked) so the banner can be specific? (Data Requirements gap 3) | network-programmer | No |
| OQ-LR-4 | Keychain "remember me" and auto-login, and iOS password AutoFill (not reachable through Unity's keyboard) | ux-designer + unity-specialist | No — post-MVP |
| OQ-LR-5 | Non-Latin usernames and character names for future markets (ASCII-only by CR-AUTH-7 / CR-AUTH-13) | game-designer / localization-lead | No — before a non-Latin locale ships |
| OQ-LR-6 | ~~Final copy for every string, including the class pitch lines (writer pass)~~ **Resolved 2026-11-27**: String Table section; "username" used throughout (not "login name"); class name, role and pitch come from the string table (user decision) | writer | Resolved |
| OQ-LR-7 | Background art for Z3 and the title treatment | art-director | No — a plain Panel Dark gradient works until then |
| OQ-LR-8 | Analytics funnel events once an analytics GDD exists (Events Fired) | analytics-engineer | No |
| OQ-LR-9 | Account recovery / forgotten password: none at MVP (no email collected); the only recovery is an admin reset (`authentication.md` EC-AUTH-8) | game-designer | No — before public launch |
