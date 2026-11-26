# Story 006: Zone Composition Wiring

> **Epic**: Party Chat
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/party-chat.md` Overview (event-driven, no tick budget), CR-PC-4 storage
**Requirement**: `TR-pc-006`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Each request type is registered with the inbound dispatcher with its delivery class and hold flag; `PartyChatRequest` is R-OD, not held, body up to 386 bytes; per-connection inbox bounds already sized for chat.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — composition in the existing zone server root.

**Control Manifest Rules (this layer)**:
- Required: composition in the zone composition root, dependencies injected
- Forbidden: singletons / static service locators for the chat service

---

## Acceptance Criteria

- [ ] **AC-1 Registration**: the zone server registers `PartyChatRequest` with the inbound dispatcher (R-OD, not held) routed to `PartyChatService.HandleRequest`; a request reaching the dispatcher reaches the service.
- [ ] **AC-2 Composition**: the zone composes one `PartyChatService` with the zone's party registry, name lookup, party client resolver, R-OD outbox, a `PartyChatThrottle` on the server wall clock, and the log seam; no tick step is added.
- [ ] **AC-3 Session end**: when a character's session ends (the same hook Consumable Use uses for `NotifySessionEnded`), `PartyChatThrottle.Release(character)` is called; Ghost / reconnect does not release.
- [ ] **AC-4 Guard chain**: the cross-cutting guard chain (session-ready → rate limit → ownership) applies to `PartyChatRequest`; its per-connection rate limit does not reject legitimate chat below 5 per 10 s (epic open item 6 — confirm the tag has no limit or a looser one).
- [ ] **AC-5 Size bound**: a 400-byte `PartyChatRequest` (max) is accepted by the dispatcher; a 401-byte one is dropped by the existing bound.

---

## Implementation Notes

- Follow Consumable Use Story 006 (`ConsumableUse` zone composition) and `PartyInboundRegistration` for the registration shape.
- Wall clock: whatever the zone already passes to `ConsumableCooldowns` (seconds as `double`).
- Session-end hook: reuse the zone's existing session-end fan-out; add a listener, don't add a new event.

---

## Out of Scope

- Story 007: end-to-end with admitted clients.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: build the zone rig used by Consumable Use Story 006 tests; inject a `PartyChatRequest` frame for a party member → `PartyChatMessage` in the outbox.
- **AC-2**: composed rig exposes the service; tick step list unchanged versus before (count / types).
- **AC-3**: 5 relays for A, end A's session → throttle tracked count for A is 0; ghost A without session end → still tracked.
- **AC-4**: 5 valid chat requests within 1 s through the dispatcher → all 5 relayed (none dropped by the guard chain).
- **AC-5**: 400-byte frame → handled; 401-byte frame → dropped, handler not called.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Composition_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Stories 003, 004, 005
- Unlocks: Story 007
