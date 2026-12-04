# Story 004: Client Request Senders

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010), `design/ux/action-bar.md` (taps → requests)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (actions go out through Foundation request interfaces whose client implementation sends the message), ADR-004 (envelope, channels)
**ADR Decision Summary**: A presenter calls a Foundation request interface; the Client implementation encodes and sends; the server validates and the result comes back as state.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#; send through `ClientZoneSession` / `IZoneClientTransport`, which already writes envelopes (`WriteEnvelope`).

**Control Manifest Rules (this layer)**:
- Required: one Client class per Foundation request interface (or one class implementing several), injected into the presenter
- Forbidden: Client code referencing `ServerLogic`

---

## Acceptance Criteria

- [ ] **Session send API**: `ClientZoneSession` gets a method to send one client message (type id + body) on the message's registered channel; it returns false and sends nothing when the session is not `Entered`.
- [ ] **Senders**: Client implementations of `ISkillCastRequestSender` (`SkillCastRequest` 0x0308), `IUseItemRequestSender` (`UseItemRequest` 0xE18E), `IAutoAttackRequestSender` (`SetAutoAttack` 0xE050), `IActionBarLayoutSender` (`SetActionBarLayout` 0xE1A0), each encoding with the existing Foundation codec.
- [ ] **Target**: a client target setter sends `SetTarget` (0xE040) and records the target for the target mirror (story 006).
- [ ] **Not entered**: a call while not `Entered` sends nothing and logs once per sender until the next entry.
- [ ] **No allocation** per send in steady state.

---

## Implementation Notes

- Today only `ActionBarHarnessFakes` (DevHarness) implement these interfaces.
- Byte layout must match what the server decodes; test with the Foundation codec's `TryRead` on the sent bytes.

---

## Out of Scope

- Story 012: wiring the senders into the presenter.

---

## QA Test Cases

- **AC Session send API**: fake transport; Entered → bytes = envelope + body; Connecting → false, nothing sent.
- **AC Senders**: for each sender, decode the captured bytes with the Foundation codec → same values (skill id + target id; request id + item id; enabled flag; full layout).
- **AC Target**: `SetTarget(42)` → one message, recorded target 42.
- **AC Not entered**: two calls before entry → nothing sent, one warning (`LogAssert`).

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientRequestSenders_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001 (session changes land together; can be done in parallel if the send path does not touch dispatch)
- Unlocks: Story 012
