# Story 011: Client Chat State and Local Cooldown Line (OQ-PCP-1)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-09)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-1 (client optimistic display), CR-PC-5 (chat history and reconnect), EC-PC-11; `design/ux/party-chat-panel.md` Gap A / OQ-PCP-1, States → "The player's own line" and "Matching queue"; `design/ux/action-bar.md` (cooldown chat line, `ILocalChatLineSink`)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

> CR-PC-1: "On submit, the client renders the sender's own message immediately in a *pending* state … The pending state resolves to *confirmed* when the server echo `PartyChatMessage` arrives, or to *failed* (error-state in place, no silent disappearance) if `PartyChatRejected` or `PartyChatThrottled` is received."
>
> CR-PC-5: "On reconnect after a Ghost session, the party chat window initializes empty. No historical messages are replayed."
>
> party-chat-panel.md Matching queue: "the client keeps a first-in, first-out queue of waiting lines: a line joins on Send and leaves when its answer arrives. A line that fails with 'no answer' stays in the queue, so a late answer still lands on it and never on the next line. The queue is emptied, and lines still Sending become 'no answer', on a zone change, a reconnect and the party ending."

**ADR Governing Implementation**: ADR-012 (shared client state behind Foundation interfaces)
**ADR Decision Summary**: One client chat state (buffer, own-line states, matching) that the chat panel will read and the action bar writes local lines into.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#; time through the injected `IClientSessionClock`; warnings through `Debug.LogWarning` like the sibling mirrors.

**Control Manifest Rules (this layer)**:
- Required: implements `ILocalChatLineSink` and `IClientZoneExitListener`; buffer size `CHAT_HISTORY_DISPLAY_COUNT` (50)
- Forbidden: sending chat from this story (the chat panel epic owns compose / send)

---

## Design (settled at readiness 2026-12-09)

New `src/Client/Mirrors/ClientChatState.cs`: `ILocalChatLineSink`, `IClientZoneExitListener`. Constructor `(ClientZoneSession session, IClientSessionClock clock, ClientPartyStateMirror party)` (null → `ArgumentNullException`); it subscribes to the party mirror's `PartyChanged` and `Disbanded`. Handlers `OnPartyChatMessage`, `OnPartyChatRejected`, `OnPartyChatThrottled` (`ClientMessageHandler` signature); composition (story 012) registers them.

Constants owned by the state: `CHAT_HISTORY_DISPLAY_COUNT` = 50; `OWN_LINE_ECHO_TIMEOUT_SECONDS` = 10.0 (party-chat-panel.md, user decision 2026-11-27).

**Read API**: `Count`; `GetLine(int index)` (0 = oldest; out of range → `ArgumentOutOfRangeException`) returns a `ChatLine` readonly struct:
- `LineId` (uint, increasing from 1, never reused in the state's lifetime, so the panel can animate a line across changes)
- `Kind`: `Member` (any received line not matched to an own line), `Own` (added by `AddOwnLine`), `Local`
- `SenderEntityId`, `SenderName` (Member; Own lines matched by an echo keep the echo's id and name; otherwise 0 / empty)
- `Text`
- `OwnState`: `None` (Member, Local), `Sending`, `Sent`, `Failed`
- `FailKind`: `None`, `Rejected`, `Throttled`, `NoAnswer`; `RejectedReason` (`PartyChatRejectedReason`, meaningful only for `Rejected`)

Reason texts ("Not sent: …") are the panel's.

**Write API**:
- `AddOwnLine(string text)` → `LineId`: appends an `Own` / `Sending` line stamped with `clock.Now` and puts it at the back of the waiting queue. Null text → `ArgumentNullException`. Called by the chat panel's send path (future epic) with the trimmed text it sends.
- `ILocalChatLineSink.AddLocalLine(string text)`: appends a `Local` line; never sent. The same kind serves "{name} is on cooldown.", "Reconnected to party chat." and "Party has disbanded." (all styled alike, party-chat-panel.md line 111).
- `Clear()`: empties lines and the waiting queue; one `Changed` if anything was there. For reconnect after Ghost and logout (CR-PC-5); its caller is out of scope.
- `Tick()`: fails with `NoAnswer` every `Sending` line whose stamp is ≥ `OWN_LINE_ECHO_TIMEOUT_SECONDS` old; those lines stay in the queue.

**Matching** (waiting queue, FIFO):
- `PartyChatMessage` whose sender id equals `session.LocalEntityId` (non-zero): the oldest waiting entry whose text equals the echo text (ordinal, after UTF-8 decode) becomes `Sent` (any `FailKind` cleared, a `NoAnswer` included) and leaves the queue. No match, or `LocalEntityId` is 0 → appended as a `Member` line.
- `PartyChatRejected` / `PartyChatThrottled`: the oldest waiting entry becomes `Failed` (`Rejected` + reason / `Throttled`), replacing a `NoAnswer`, and leaves the queue. Empty queue → ignored (no line, no warning).

**Buffer**: every kind counts toward the 50; the 51st line drops the oldest. A dropped line that was still waiting keeps its queue entry (as a placeholder with no line), so the answer meant for it is used up on it and later answers stay in step.

**Party end** (from the party mirror's events):
- `Disbanded` → clear lines and queue.
- `PartyChanged` with `HasParty` true and `IsInParty` false → clear.
- `PartyChanged` with `HasParty` true and a `PartyId` different from the last one seen while `HasParty` was true → clear (rejoining shows an empty chat).
- `PartyChanged` with `HasParty` false (zone exit) → nothing: lines are kept across a zone change (party-chat-panel.md, decision 2026-11-27).

**Zone exit** (`OnZoneExit`): lines kept; every `Sending` line becomes `Failed` / `NoAnswer`; the queue is emptied (answers from the old connection can't arrive).

**Change event**: `Changed` (`Action`) is raised once per message, local add, own-line add, `Tick`, `Clear`, party end or zone exit that changed the state, after the change is committed; never when nothing changed.

**Malformed bodies**: a body that fails `PartyChatMessage.TryRead` / `PartyChatRejected.TryRead` / `PartyChatThrottled.TryRead` is dropped with one warning per message type for the state's lifetime.

---

## Acceptance Criteria

- [ ] **Buffer**: a valid `PartyChatMessage` (0xE192) from another entity appends a `Member` line (sender entity id, server-sourced name, decoded text); with 51 lines the first is dropped and 50 remain (`CHAT_HISTORY_DISPLAY_COUNT`); `LineId`s increase and are never reused.
- [ ] **Local line**: `AddLocalLine(text)` appends a `Local` line with that text and no sender; nothing is sent (the state has no send path).
- [ ] **Own lines**: `AddOwnLine` appends a `Sending` line; the matching rules above turn it `Sent` (echo with the same text), `Failed` / `Rejected` with the reason (0xE193), `Failed` / `Throttled` (0xE194), or `Failed` / `NoAnswer` once `Tick()` runs ≥ 10 s after it was added (not before). A `NoAnswer` line stays waiting: a late echo makes it `Sent`, a late rejection or throttle replaces the reason.
- [ ] **Ordering**: with lines A then B waiting, a rejection fails A and leaves B `Sending`; an echo of B's text makes B `Sent` while A still waits; an own echo with no waiting match, or any echo while `LocalEntityId` is 0, is appended as a `Member` line.
- [ ] **Party end**: `Disbanded`, an update leaving `IsInParty` false, or a new `PartyId` clears lines and queue; a zone exit (`HasParty` false) keeps the lines.
- [ ] **Zone exit**: `OnZoneExit` keeps lines, turns `Sending` lines into `NoAnswer` and empties the queue (a later rejection is ignored); `Clear()` empties everything.
- [ ] **Change event**: exactly one `Changed` per state-changing call listed above, raised after the change; none for an ignored answer, a `Tick` with nothing expired, a `Clear` of an empty state, or a malformed body.
- [ ] **Malformed**: a malformed body of each of the three types is dropped with one warning per type (a second malformed body of the same type logs nothing).
- [ ] **No allocation**: `Tick()`, `OnPartyChatRejected` and `OnPartyChatThrottled` allocate nothing after the first warnings (measured with `GC.GetAllocatedBytesForCurrentThread`).

---

## Implementation Notes

- The own-line `Sending` entry is created by the chat panel's send path (future epic) through `AddOwnLine`; this story provides the state and its transitions.
- Store lines in a fixed ring of 50 `ChatLine` values; the waiting queue holds `LineId`s (a placeholder id for a dropped line simply finds no line to update).
- `PartyChatMessage.TryRead` allocates the name; decoding the text allocates one string. Both are acceptable (chat rate is capped at 5 per 10 s per sender).
- Look up a line by `LineId` by scanning the ring (≤ 50); no dictionary needed.

---

## Performance

Received lines allocate their name and text strings (bounded by the server's chat throttle). `Tick()` runs every frame and must not allocate (AC No allocation); the rejection and throttle handlers also allocate nothing.

---

## Out of Scope

- The chat panel screen, compose / send and `PartyChatRequest` (its own epic).
- Reason texts ("Not sent: …"), the throttle estimate (own echo arrival times, OQ-PCP-2) and Send's throttle countdown.
- The "Party has disbanded." 2 s sequence and "Reconnected to party chat." line: the panel writes them with `AddLocalLine`.
- The caller of `Clear()` on reconnect after Ghost and logout (reconnect / login flow).
- Registering the handlers and calling `Tick()` (story 012).

---

## QA Test Cases

- **AC Buffer**: 51 messages → 50 kept, the first dropped; ids increasing.
- **AC Local line**: add → present, kind `Local`, no sender.
- **AC Own lines**: sending + echo → sent (keeps echo id / name); sending + rejection (each reason) → failed with that reason; sending + throttle → failed throttled; Tick at 9.99 s → still sending; Tick at 10 s → no answer; no-answer + late echo → sent; no-answer + late rejection → rejected.
- **AC Ordering**: A, B + rejection → A failed, B sending; A, B + echo of B → B sent, A sending; two lines with the same text + one echo → the older is sent; own echo with an empty queue → `Member` line; echo while `LocalEntityId` 0 → `Member` line; rejection with an empty queue → ignored, no `Changed`.
- **AC Buffer drop while waiting**: own line A pushed out by 50 messages, then B added, then a rejection → B still sending (the rejection went to A's placeholder).
- **AC Party end**: party → solo → empty; disband → empty; new `PartyId` → empty; zone exit then same party snapshot → lines kept.
- **AC Zone exit**: sending line → no answer, queue empty, later rejection ignored; `Clear()` → empty with one `Changed`, second `Clear()` → no `Changed`.
- **AC Malformed**: one warning per type, none on repeat.
- **AC No allocation**: Tick (with and without an expiry), rejection, throttle.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientChatState_tests.cs` — must exist and pass

**Status**: [x] Created — ClientChatState_tests.cs 65 tests (51 at dev-story + 14 from code review); suite !Database 10368/10368 (2026-12-09 16:03Z)

---

## Dependencies

- Depends on: Story 001 (dispatcher, `IClientZoneExitListener`), Story 010 (`ClientPartyStateMirror` events), Story 014 (`LocalEntityId`) — all Complete
- Unlocks: Story 012

---

## Implementation Notes (dev-story 2026-12-09)

- `ChatLine` and its three enums (`ChatLineKind`, `ChatOwnLineState`, `ChatFailKind`) share `src/Client/Mirrors/ChatLine.cs`.
- `Changed` is raised when the **visible lines** change. An answer used up on a dropped line's placeholder changes nothing visible and raises nothing (tested).
- Each waiting-queue entry keeps its line's text and send time, so a dropped line's placeholder still matches its own echo, and `Tick()` needs no line lookup for entries that have not expired.
- A new `PartyId` clears only once a party has been seen (`_lastPartyId` non-zero): the first party of a fresh state keeps lines such as "Reconnected to party chat.".
- Code review 2026-12-09: `Clear()` also forgets the last party id (reconnect / logout), while the party-end path keeps it, so a new party after a disband still clears "Party has disbanded."; `Tick()` marks each timed-out queue entry so it is not rescanned each frame; the panel must write "Party has disbanded." from its own `Disbanded` handler subscribed after this state (documented).

---

## Completion Notes
**Completed**: 2026-12-09
**Criteria**: 9/9 passing (all automated, `ClientChatState_tests.cs` 65 tests)
**Deviations**: Advisory — `Changed` is raised when the visible lines change (an answer used up on a dropped line's placeholder raises nothing); `Clear()` also forgets the last party id (code review: keeps a "Reconnected to party chat." line when the next session's first party has another id), while the party-end path keeps it; `ChatLine` and its three enums share `ChatLine.cs`. All noted in Implementation Notes.
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/ClientChatState_tests.cs` (suite !Database 10368/10368)
**Code Review**: Complete (`/code-review` 2026-12-09, APPROVED WITH SUGGESTIONS; all applied except a stale different-id update test and splitting the no-alloc test). QL-TEST-COVERAGE and LP-CODE-REVIEW skipped (lean mode).
