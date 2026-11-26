# Story 003: Use Request — Happy Path and Execution

> **Epic**: Consumable Use
> **Status**: Complete (2026-11-26)
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 4 h (set at `/story-readiness` 2026-11-26)

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 3 Steps 3–6, Atomicity note, Rule 6, F-CUS-1, F-CUS-2, EC-7, EC-11
**Requirement**: `TR-cus-002`, `TR-cus-004` (dedup and rate limit)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-001 Amendment A1; ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Dedup on `(charId, messageType, requestId)` for `SESSION_TTL_SECONDS`, a duplicate returns the cached `UseItemResult` without re-processing; 10 requests per second per character (ADR-001, cited for `UseItemRequest` in ADR-014). The request runs on the tick, sequentially per character, so validation, consume, regen and cooldown start form one uninterruptible step.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: `ApplyRegen` / `ApplyManaRegen` are the only HP / MP write paths; magnitudes and cooldowns read from the Item Database at use time
- Required: dedup key `(charId, messageType, requestId)`; `messageType` from the envelope (A1)
- Forbidden: `(charId, requestId)` alone as the key

---

## Acceptance Criteria

- [x] **AC-1 Execution**: for a live character with the item, no active cooldown and a valid RestoreHP potion: `ConsumeItem(itemId, 1)` is called once, then `ApplyRegen(entity, EffectMagnitude)`, then the HP cooldown starts with the item's `CooldownSeconds`; the reply is `UseItemResult { requestId, itemId, newResourceValue = FloorToInt(new HP), newInventoryQuantity = total count of itemId across all bag slots }`. Same for RestoreMP via `ApplyManaRegen` and the MP cooldown (AC-CUS-06 server side).
- [x] **AC-2 Clamp**: CurrentHP 450, MaxHP 500, HP Small (80) → `newResourceValue = 500`, quantity decremented by 1 (AC-CUS-20b, AC-CUS-21). Worked examples: 310 / 770 + 220 → 530; MP 200 / 1430 + 500 → 700.
- [x] **AC-3 FIFO**: HP Small in slots 3 and 7 → slot 3 decrements, slot 7 unchanged; `newInventoryQuantity` is the sum of both (AC-CUS-22, Rule 3 Step 6).
- [x] **AC-4 Shared cooldown**: a use of HP Medium (no hotbar involved) leaves the HP cooldown at Medium's `CooldownSeconds`; a second HP request of any tier before expiry is rejected `RejectedOnCooldown` (AC-CUS-12, EC-7). An MP request is still accepted.
- [x] **AC-5 Dedup**: a duplicate `(charId, UseItemRequest type, requestId)` within the window returns the cached `UseItemResult` bytes and changes nothing (no second consume, regen or cooldown); a `UseItemRejected` is cached the same way. A `BuyRequest` with the same `requestId` is not a hit (A1).
- [x] **AC-6 Rate limit**: the 11th new `UseItemRequest` within 1 s from one character gets no execution and is answered `UseItemRejected(RejectedRateLimited)`.
- [x] **AC-7 Last unit**: using the last unit → `newInventoryQuantity = 0`; the inventory change emits its normal bag sync (`InventorySlotUpdate`) (EC-6 server side).

---

## Implementation Notes

- New `src/ServerLogic/ConsumableUse/ConsumableUseService.cs` (handler) — mirror `NpcShopService`'s shape (dependencies by interface: inventory, character stats, item database, death-state reader, cooldowns, request cache, outbox).
- **Request cache**: use a second `ShopRequestCache` instance (UseItemResult 16 B fits `MAX_CACHED_BODY_BYTES = 32`); A1 allows a store per subsystem. **Name kept (user decision 2026-11-26 at readiness)**: no rename; add one doc line to `ShopRequestCache` saying Consumable Use also uses it. Do not fork the code.
- **EntityID**: take it from `InboundRequestContext.SenderEntityId` (the character id from `CharacterId`); no new resolver.
- **`newInventoryQuantity`**: there is no count API on `IInventoryService`; sum `GetSlot(charId, i)` quantities for `itemId` over `0 .. InventoryConstants.INVENTORY_SLOT_COUNT - 1` after the consume (no allocation). Do not add a new inventory API in this story.
- **Rate-limit reply (decided 2026-11-26 at Story 001 readiness)**: when `ShopRequestCache.TryBegin` returns `RateLimited`, send `UseItemRejected(requestId, RejectedRateLimited = 5)`; nothing executed or cached.
- `newResourceValue` is `FloorToInt` of the post-regen value from Character Stats (CR-NET-7.2).
- The checks that can reject run in Story 004; this story may implement the full order but tests only the success path and the shared-cooldown rejection.

---

## Performance

Runs on the server tick per request; budget: no per-request heap allocation on the success, cooldown-reject and dedup-hit paths (reply bodies built into a reused buffer, as `NpcShopService` does). No client or rendering impact.

---

## Out of Scope

- Story 004: every other rejection path; auto-attack independence.
- Story 005: clearing dedup and cooldowns on zone entry.
- Story 006: dispatcher registration and the irreversible-write hold.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.* Fakes: inventory (slot map), stats (HP / MP / max), item database from the real potion records, fake clock, recording outbox.

- **AC-1**: HP 100 / 500, HP Small → consume order and call log `[ConsumeItem, ApplyRegen, Start(HP)]`, result `{r, id, 180, n−1}`; MP path likewise.
- **AC-2**: the three worked examples → expected `newResourceValue`.
- **AC-3**: stacks 2 @ slot 3 and 5 @ slot 7 → slot 3 = 1, slot 7 = 5, `newInventoryQuantity = 6`.
- **AC-4**: HP Medium use → cooldown remaining = Medium record value; HP Small next → `RejectedOnCooldown`, nothing consumed; MP Small → accepted.
- **AC-5**: same requestId twice → one consume, two identical result byte arrays; rejection cached; BuyRequest-type key with same id → `New`.
- **AC-6**: 11 distinct ids within 1 s on a fixed fake clock. `ShopRequestCache` counts every new key, including ones that end rejected, so: request 1 (HP) executes, requests 2–10 are answered `RejectedOnCooldown` (or MP once), request 11 → `UseItemRejected(RejectedRateLimited)`, no consume / regen / cooldown change and nothing cached for it.
- **AC-7**: single unit → result quantity 0, slot-update sync emitted.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Use_tests.cs` — must exist and pass

**Status**: [x] Created and passing (22/22, 2026-11-26)

---

## Dependencies

- Depends on: Story 001 (codecs, ids), Story 002 (cooldowns)
- Unlocks: Stories 004, 005, 006

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 7/7 passing (all covered by automated tests)
**Deviations**: Advisory — (1) AC-1 order: `ConsumableCooldowns` is concrete, so `Start(HP)` is not in the call log; the test asserts the cooldown is inactive at regen time and active with the record's duration afterwards. (2) Some Story 004 paths already implemented: `RejectedInvalidItem` (no HP/MP type, magnitude or cooldown not finite / out of range), `ServerError` (quantity != 1, exception after the consume — cached so a retry consumes nothing, unexpected `ConsumeItem` failure), `RejectedNoItem` on a locked stack. Story 004 still owns `RejectedInvalidTarget` (needs Max HP / MP reads on `IConsumableStats`) and its rejection tests. (3) One doc sentence in `ShopRequestCache.cs` (user decision at readiness: name kept).
**Test Evidence**: Integration: `tests/EditMode/ConsumableUse/ConsumableUse_Use_tests.cs` — 22 cases (15 [Test] + 7 [TestCase]), 22/22; full EditMode `-testCategory "!Database"` 9112/9113 (13:17:43Z), the 1 failure is unrelated flaky TD-117.
**Code Review**: Complete — CHANGES REQUIRED → "fix all" applied 2026-11-26.
**Story 006 needs**: an `IConsumableStats` adapter over `CharacterStats`, a dedicated `ShopRequestCache` instance, dispatcher registration of `HandleUseItem`, `NotifySessionEnded` on session end.
