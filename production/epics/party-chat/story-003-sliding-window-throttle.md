# Story 003: Sliding-Window Throttle

> **Epic**: Party Chat
> **Status**: Ready
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-4, EC-PC-5, AC-PC-8, AC-PC-12 (server side), TK-PC-3, TK-PC-4
**Requirement**: `TR-pc-003`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Requests are processed on the tick in arrival order per connection; ephemeral per-character server state lives in the owning ServerLogic component.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: tuning values data-driven (`PARTY_CHAT_RATE_MAX = 5`, `PARTY_CHAT_RATE_WINDOW_SECONDS = 10`); time from an injected clock
- Forbidden: `Time.*` / `DateTime.Now` in server logic; unbounded growth of per-character state

---

## Acceptance Criteria

- [ ] **AC-1 True sliding window**: per `CharacterID`, up to `RATE_MAX` timestamps; `IsThrottled(c, now)` is true when `RATE_MAX` stored timestamps are within the last `WINDOW` seconds. A timestamp exactly `WINDOW` old no longer counts (AC-PC-8: at T = 10 s from message 1 the next message succeeds).
- [ ] **AC-2 Only relays consume**: the check and the record are separate calls (`IsThrottled`, `RecordRelay`); nothing is recorded by a check alone, so rejected and discarded messages use no slot.
- [ ] **AC-3** (AC-PC-8): 5 records at t = 0, 1, 2, 3, 4 → throttled at t = 9.999; not throttled at t = 10.0; after recording at 10.0, throttled again until t = 11.0.
- [ ] **AC-4 No boundary burst**: 5 records at t = 9.9 → throttled at t = 10.1 (a fixed window would allow it).
- [ ] **AC-5 Arrival order** (EC-PC-5): with 4 recorded, two requests at the same `now`: first not throttled → recorded; second throttled.
- [ ] **AC-6 Survives reconnect** (AC-PC-12 server side): state is keyed by `CharacterID`, not connection; nothing in this class clears on Ghost / reconnect. 3 records, then 2 more allowed, the 6th throttled.
- [ ] **AC-7 Bounded**: `Release(CharacterID)` removes a character's buffer (called at session end, Story 006); per-character storage is a fixed `RATE_MAX` buffer, no growth with message count.

---

## Implementation Notes

- New `src/ServerLogic/PartyChat/PartyChatThrottle.cs`; constructor takes `Func<double> nowSeconds` (as Consumable Use did) and the two config values.
- `Dictionary<CharacterID, ring buffer>` with preallocated `double[RATE_MAX]`; pool or reuse arrays on `Release` if simple.
- Validate config: `RATE_MAX` in [2, 10], `WINDOW` in [5, 30] (tuning knob safe ranges); fail at construction otherwise.
- "Session end" means the character session is released (TTL / logout), not Ghost; the GDD requires the counter to survive reconnect within the window.

---

## Out of Scope

- Story 004: calling the throttle in relay order (after solo check, before eligibility), sending `PartyChatThrottled`.
- Story 006: wiring `Release` to session end.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Fake clock as a mutable `double`.

- **AC-1/3**: as stated; boundary at exactly 10.0.
- **AC-2**: 10 `IsThrottled` calls with no record → never throttled.
- **AC-4**: as stated.
- **AC-5**: as stated.
- **AC-6**: 3 records, (no reset call exists), 2 records → 6th check throttled.
- **AC-7**: record 5 for A, `Release(A)` → A not throttled; B unaffected; tracked-count property drops to 0. Invalid config (RATE_MAX 1, WINDOW 31) → throws.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Throttle_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Story 004
