# Story 004: Repeat-Request Cache and Rate Limit

> **Epic**: NPC Shop
> **Status**: Complete
> **Layer**: Feature
> **Type**: Logic
> **Estimate**: 4 h (raised from 3 h at `/story-readiness` 2026-11-23: tickets, `Abandon`, eviction rules)
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/npc-shop.md` CR-SHOP-5 note; ADR-001 Decisions 1 and 5, Amendment A1
**Requirement**: `TR-shop-005`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001: Purchase Transaction Integrity
**ADR Decision Summary**: Deduplicate on `(charId, messageType, requestId)` within `SESSION_TTL_SECONDS`; a duplicate returns the cached result without re-processing; 10 Buy/Sell requests per second per character (sliding 1-second window per `charId`), excess → `RejectedRateLimited`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#, no engine API.

**Control Manifest Rules (this layer)**:
- Required: `messageType` taken from the envelope, never hardcoded (A1); dedup window 300 s
- Guardrail: bounded memory per character; no per-request allocation (this story: none on any path — fixed slot buffers)

---

## API (decided at `/story-readiness` 2026-11-23)

`ShopRequestCache` in `src/ServerLogic/NpcShop/ShopRequestCache.cs`, namespace `IronGrind.ServerLogic.NpcShop` (assembly `IronGrind.ServerLogic`).

- Constructor: `ShopRequestCache(Func<double> clockSeconds)` — the same clock shape as `NpcInteractionSessionTracker`; null throws.
- `ShopRequestBeginResult TryBegin(CharacterID charId, ushort messageType, uint requestId, out ShopRequestTicket ticket, out ShopCachedReply reply)` — `ShopCachedReply` is a `readonly ref struct` exposing `MessageType` and `Body` (`ReadOnlySpan<byte>` over the slot buffer, valid until the next call on this cache; `default` unless the result is `Hit`). Results:
  - `New` — no entry; an in-flight entry is created; `ticket` is valid; the caller runs the handler.
  - `Hit` — a completed entry; `reply` holds the cached message type and body; the caller enqueues it to the owning client through the outbox (same path as the original reply).
  - `InFlight` — the key is still running; the caller sends nothing.
  - `RateLimited` — the caller sends `RejectedRateLimited(requestId)`; nothing is stored.
- `void Complete(in ShopRequestTicket ticket, ushort resultMessageType, ReadOnlySpan<byte> resultBody)` — stores the result for the ticket's entry. A body longer than `MAX_CACHED_BODY_BYTES` throws `ArgumentException`. A stale ticket (entry cleared or replaced since `TryBegin`) is a no-op: nothing is cached (the caller still sends its original reply).
- `void Abandon(in ShopRequestTicket ticket)` — removes the ticket's in-flight entry (handler fault); the next retry of the key runs again. A stale ticket is a no-op.
- `void ClearCharacter(CharacterID charId)` — drops all the character's entries (in flight and completed) and resets its eviction-warning flag; rate-limit history is kept. Subscribed to `NpcInteractionSessionTracker.SessionOpened` at composition (see Out of Scope).
- `void NotifySessionEnded(CharacterID charId)` — drops all the character's entries **and** its rate-limit history (same name and meaning as the tracker's method).
- `ShopRequestTicket`: readonly struct of `(CharacterID, messageType, requestId, generation)`; every new entry gets a fresh `generation` from a cache-wide counter.
- Constants: `DEDUP_WINDOW_SECONDS = 300.0` (`SESSION_TTL_SECONDS`), `MAX_ENTRIES_PER_CHARACTER = 32`, `MAX_CACHED_BODY_BYTES = 32` (largest body is `SellResult` 17 B), `RATE_LIMIT_MAX_REQUESTS = 10`, `RATE_LIMIT_WINDOW_SECONDS = 1.0`. These are ADR-001 anti-abuse constants, not tuning knobs.

**Rate-limit decision (gap 1):** a dedicated sliding-window counter in this cache, **not** a tick gap in `CrossCuttingRpcGuardChain`. Reasons: the guard chain limits each `RpcTypeTag` separately (Buy and Sell would get 10/s each, 20/s together; the ADR says 10 per character); it runs before dedup, so a retransmitted duplicate inside one tick would be rate-limited instead of answered from the cache (breaks AC-1/AC-3); and it cannot send `RejectedRateLimited(requestId)`. `BuyRequest` / `SellRequest` therefore stay unlimited in the guard chain. Counter: per character, a ring of 10 timestamps of accepted new requests; a new request passes iff fewer than 10 are stored or the oldest is at least 1.0 s old (`now - oldest >= 1.0`).

**Check order (gap 2):** `TryBegin` looks up the dedup key first. `Hit` and `InFlight` never touch the rate limiter. Only a key with no entry is rate-checked; a `RateLimited` request is not recorded in the window and not cached.

---

## Acceptance Criteria

- [x] **AC-1 Hit**: after `TryBegin(c, T, r)` → `New` and `Complete` with `(resultType, body)`, a second `TryBegin(c, T, r)` within 300 s returns `Hit` with the same message type and the same body bytes; the caller does not run the handler — no gold, inventory or store change. Any number of further hits return the same reply.
- [x] **AC-2 Key parts**: `(c, Buy, 1)` and `(c, Sell, 1)` are distinct entries; `(c1, Buy, 1)` and `(c2, Buy, 1)` are distinct. The cache never compares against a hardcoded message id — `messageType` is the caller-supplied envelope value (A1).
- [x] **AC-3 In flight**: a `TryBegin` of a key whose entry is still in flight (Buy waiting on `BeginPurchase`) returns `InFlight`; the handler is not run again and no reply is sent; the client receives the one result when the original completes. After `Complete` the key returns `Hit`.
- [x] **AC-4 Window and reset**: the window starts at the entry's first `TryBegin` (`New`). At `+299.9 s` the key returns `Hit`; at `+300 s` the entry is forgotten and `TryBegin` returns `New` (runs again). `ClearCharacter(c)` (wired to `SessionOpened`; the client counter restarts at 0 — epic open item 7) drops c's entries at once, other characters untouched. Rejection results (`Rejected*` other than the cache's own `RateLimited`) are cached through `Complete` exactly like successes.
- [x] **AC-5 Rate limit**: from one character, 10 new keys within 1 s → `New`; the 11th new key before the oldest is 1.0 s old → `RateLimited` (caller sends `RejectedRateLimited(requestId)`), nothing stored, not counted; Buy and Sell share the one window; duplicates (`Hit` / `InFlight`) neither count nor get rate-limited; another character is unaffected; once the oldest accepted request is 1.0 s old, a new key passes again.
- [x] **AC-6 Ticket and failure**: `Abandon(ticket)` removes the in-flight entry so the next `TryBegin` of the key returns `New`. A stale ticket — the entry was cleared by `ClearCharacter` / `NotifySessionEnded`, expired, or replaced by a newer entry for the same key — makes `Complete` and `Abandon` no-ops: in particular, after `ClearCharacter(c)` and a new `TryBegin(c, Buy, 1)`, completing the **old** ticket does not cache its result under the new entry. `Complete` with a body over 32 bytes throws `ArgumentException`.
- [x] **AC-7 Bound**: at most 32 entries per character. A `New` key at the cap evicts the oldest **completed** entry (expired entries are purged first, without warning); an in-flight entry is never evicted. If all 32 are in flight, `TryBegin` returns `RateLimited`, stores nothing, and logs a warning. Evicting a completed entry younger than 300 s logs one warning per character, then no more until that character's entries are next cleared. `NotifySessionEnded(c)` drops all c's entries and rate-limit history.
- [x] **AC-8 No allocation**: after a warm-up (character's first entry), `TryBegin` (all four results), `Complete`, `Abandon` and `ClearCharacter` allocate no managed memory (each slot owns a fixed 32-byte buffer; per-character state is pooled or reused).

---

## Implementation Notes

- Per-character state: a fixed array of 32 slots `(state: Empty | InFlight | Done, messageType, requestId, generation, beginTime, resultType, resultLength, byte[32] buffer)` plus a 10-entry timestamp ring and the eviction-warning flag. Linear scan of 32 slots is fine (no hashing, no allocation). Allocate a character's state once, on its first `New`; `NotifySessionEnded` may return it to a small pool.
- Expiry is lazy: checked in `TryBegin` when the key is found (`now - beginTime >= 300` → treat as absent, free the slot).
- Logging: `Debug.LogWarning` with the char id and the counts; no stack trace needed.
- Story 002 follow-up: `SessionOpened` subscriber re-entrancy (a subscriber that calls `Close` / `Open` on the tracker from inside the event) — add one tracker test in this story's test file, since this cache is the first production subscriber.

---

## Out of Scope

- Stories 005 / 006: the Buy/Sell handlers that call `TryBegin` / `Complete` / `Abandon` and enqueue replies to the outbox.
- Composition wiring: subscribing `ClearCharacter` to `NpcInteractionSessionTracker.SessionOpened`, and calling `NotifySessionEnded` on logout / disconnected-session expiry. No production caller of the tracker's `NotifySessionEnded` exists yet either; both are wired together with the shop handlers at the composition root.
- `UseItemRequest` dedup (Consumables epic) — separate store per subsystem is allowed by A1's scope rule.
- Guard-chain changes: `BuyRequest` / `SellRequest` stay unlimited in `CrossCuttingRpcGuardChain`.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-19; refined at `/story-readiness` 2026-11-23.* Tests drive the cache directly with a fake clock (`Func<double>` over a field) and a counting fake handler; message types in tests come from `BuyRequest.MessageTypeId` / `SellRequest.MessageTypeId`.

- **AC-1**: New → Complete(BuyResult type, 13 bytes) → TryBegin same key twice → `Hit` both times, type and bytes equal, handler count 1.
- **AC-2**: the three pairs → each second key returns `New` (handler count 2 per pair).
- **AC-3**: New, then same key → `InFlight` (handler count 1, replies 0); Complete → next TryBegin `Hit`.
- **AC-4**: clock +299.9 → `Hit`; +300 → `New`; `ClearCharacter(c)` → `New` at once, other character's entry still `Hit`; a Complete with `RejectedInsufficientGold` type → later `Hit` returns it.
- **AC-5**: 10 new keys over 0.9 s → `New`; 11th → `RateLimited`, then the same key again → `RateLimited` (not stored); mix 5 Buy + 5 Sell → 11th of either `RateLimited`; a `Hit` at request 11 still returns `Hit`; other character 10 more → `New`; clock to first + 1.0 → `New`.
- **AC-6**: Abandon → `New` on retry; ClearCharacter, new TryBegin(c, Buy, 1), Complete(old ticket, bytes A) → key still `InFlight`, then Complete(new ticket, bytes B) → `Hit` returns B; Abandon(old ticket) after a new entry → new entry untouched; 33-byte body → `ArgumentException`.
- **AC-7**: 32 completed ids + 1 → oldest evicted (`New` on retry), one warning; a 34th → no second warning; after expiry purge no warning; 32 in flight + 1 → `RateLimited` + warning, all 32 still `InFlight`; NotifySessionEnded → all `New`, rate window empty.
- **AC-8**: warm up, then `GC.GetAllocatedBytesForCurrentThread()` delta over a loop of TryBegin (each result) / Complete / Abandon / ClearCharacter → 0 (log calls excluded).
- **Story 002 follow-up**: a `SessionOpened` subscriber that calls `Close` then `Open` on the tracker → no exception, later subscribers still run, tracker state consistent.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/NpcShop/NpcShop_RequestCache_tests.cs` — must exist and pass

**Status**: [x] Created — 54 tests, all passing (full EditMode `!Database` 8802/8802, 2026-11-23)

---

## Dependencies

- Depends on: Story 002 (`NpcInteractionSessionTracker.SessionOpened`, Complete), Story 003 (`RejectedRateLimited` codec, `BuyRequest` / `SellRequest` / result type ids, Complete)
- Unlocks: Stories 005, 006

---

## Completion Notes

**Completed**: 2026-11-23
**Criteria**: 8/8 passing (all automated)
**Deviations** (advisory):
- Added at `/code-review`: the all-in-flight warning logs once per character until its entries are cleared (those rejections are not counted, so an unthrottled log could be flooded; ADR-014 Decision 4a); a clock step back lets rate-limited requests through (oldest recorded time in the future) and keeps entries (never expired early).
- QA case AC-4 names `RejectedInsufficientGold`; the Story 003 message is `RejectedInsufficientFunds` (the test uses it).
**Test Evidence**: Logic — `tests/EditMode/NpcShop/NpcShop_RequestCache_tests.cs`, 54 tests (incl. SessionOpened → ClearCharacter wiring and the Story 002 re-entrancy follow-up)
**Code Review**: Complete (`/code-review` 2026-11-23: CHANGES REQUIRED → all fixed); lean mode, QL-TEST-COVERAGE and LP-CODE-REVIEW skipped
**Follow-up for Stories 005/006**: wire `ShopRequestCache.ClearCharacter` to `NpcInteractionSessionTracker.SessionOpened`, and call `NotifySessionEnded` on both the cache and the tracker (logout / disconnected-session expiry) — no story names this yet. Per-character cache state is freed only by `NotifySessionEnded`.
