# Story 004: Client Request Senders

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M (~4–6 h: session send path, 5 senders, target record, tests)

## Context

**GDD**: `design/gdd/combat-ui.md` (TR-cui-010), `design/ux/action-bar.md` (taps → requests), `design/gdd/skill-system.md` (CR-SK-1 request fields; V-1 caster = sender, V-2 stale tick)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (actions go out through Foundation request interfaces whose client implementation sends the message), ADR-004 (envelope, channels)
**ADR Decision Summary**: A presenter calls a Foundation request interface; the Client implementation encodes and sends; the server validates and the result comes back as state.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#; send through `ClientZoneSession` / `IZoneClientTransport`. The session today writes only the 10-byte `ServerMessageEnvelope` (`WriteEnvelope`); requests need the 14-byte `ClientEntityMessageEnvelope` (below).

**Control Manifest Rules (this layer)**:
- Required: one Client class per Foundation request interface (or one class implementing several), injected into the presenter
- Forbidden: Client code referencing `ServerLogic`

*Readiness 2026-12-04 (user "fix all"):* the server registers every request with `CarriesSenderEntityId = true` (`InboundRequestDispatcher`), so it reads a 14-byte envelope whose sender entity id must be owned by the connection (guard chain `RegisterEntityOwnership`, otherwise `RejectedUnknownEntity`). The client learns its own entity id from story 014 (`ClientZoneSession.LocalEntityId`).

---

## Acceptance Criteria

- [x] **Session send API**: `ClientZoneSession` gets a method that sends one client request: it writes a `ClientEntityMessageEnvelope` (message type id, the session's next sequence number, `_lastServerTick`, sender entity id = `LocalEntityId` from story 014) followed by the given body, into the session's send buffer, and hands it to `IZoneClientTransport.Send`. It returns false and sends nothing when the session is not `Entered` (and so whenever `LocalEntityId` is 0).
- [x] **Delivery class**: `NgoZoneClientTransport` chooses the delivery from the message's routing entry instead of "Heartbeat unreliable, everything else reliable": `SkillCastRequest` (0x0308, U-U) goes `Unreliable`; the R-OD requests (0xE040, 0xE050, 0xE18E, 0xE1A0) go `Reliable` (reliable ordered); unknown ids stay `Reliable`. The choice is a pure function (`MessageTypeId → NetworkDelivery`) unit-tested without NGO.
- [x] **Senders**: Client implementations of `ISkillCastRequestSender` (`SkillCastRequest` 0x0308), `IUseItemRequestSender` (`UseItemRequest` 0xE18E), `IAutoAttackRequestSender` (`SetAutoAttack` 0xE050), `IActionBarLayoutSender` (`SetActionBarLayout` 0xE1A0), each encoding its body with the existing Foundation codec. The bytes on the wire decode with the server's path: envelope via `MessageEnvelopeCodec.TryRead` as `ClientEntityMessageEnvelope` (sender = local entity id), body via the codec's `TryRead` / `TryReadBody`.
- [x] **Skill cast fields**: the `SkillCastRequest` body sets `casterEntityId` = the session's `LocalEntityId` (V-1) and `clientTickNumber` = the last server tick the session has seen (`_lastServerTick`, the same value as the envelope tick), so a request sent right after a server message passes V-2 (`serverTick − clientTickNumber ≤ CAST_STALE_TICK_TOLERANCE`).
- [x] **Target**: a new Foundation interface `ITargetRequestSender` with `void SendSetTarget(uint targetEntityId)` (0 = clear), and its Client implementation, which sends `SetTarget` (0xE040) and records the id in a Client `ClientTargetSelection` (`uint LastSentTargetId`, set only when the send succeeded). Story 006 reads `ClientTargetSelection` and decides the hostile / friendly slot from the entity type it knows from the snapshot; this story does not classify.
- [x] **Not entered**: a call while not `Entered` sends nothing and logs one warning per sender until the next entry (the next `Entered` re-arms the warning).
- [x] **No allocation** per send in steady state (after the first send of each sender): asserted with Unity Test Framework `Assert.That(() => …, Is.Not.AllocatingGCMemory())` (`using Is = UnityEngine.TestTools.Constraints.Is;`), not `GC.GetAllocatedBytesForCurrentThread` (TD-121: it measures nothing on Mono).

---

## Implementation Notes

- Today only `ActionBarHarnessFakes` (DevHarness) implement these interfaces; add `ITargetRequestSender` to the fakes so the harness still compiles.
- Byte layout must match what the server decodes; test with the Foundation codecs on the captured bytes.
- The send path reuses the session's single send buffer and sequence counter (heartbeats share the counter; the server's per-type U-U stale check only needs it to increase).
- The session stays on the main thread (ADR-008); senders are called from the presenter on the main thread.

## Performance

No allocation per send (AC above); one message per tap or toggle, nothing per frame.

---

## Out of Scope

- Story 012: wiring the senders into the presenter.
- Story 014: the `LocalPlayerIdentity` message and `ClientZoneSession.LocalEntityId` (tests here set the session up with a fake identity message).
- Story 006: the target mirror (`HostileTargetId` / `FriendlyTargetId`), which reads `ClientTargetSelection`.
- Tapping an entity in the world to select a target (no story yet; the setter exists for it).

---

## QA Test Cases

- **AC Session send API**: fake transport; session Entered with `LocalEntityId = 7` → captured bytes = 14-byte envelope (type, sequence, last server tick, sender 7) + body; Connecting / AwaitingEntry → false, nothing sent.
- **AC Delivery class**: 0x0308 → Unreliable; 0xE040 / 0xE050 / 0xE18E / 0xE1A0 / 0xE134 → Reliable; Heartbeat → Unreliable; unknown id → Reliable.
- **AC Senders**: for each sender, decode the captured bytes → same values (skill id + target id; request id + item id; enabled flag; full layout) and sender 7 in the envelope.
- **AC Skill cast fields**: after a server message with tick 500, `SendSkillCastRequest` → `casterEntityId == 7`, `clientTickNumber == 500`.
- **AC Target**: `SendSetTarget(42)` → one message, `LastSentTargetId == 42`; while not Entered → nothing sent, `LastSentTargetId` unchanged.
- **AC Not entered**: two calls before entry → nothing sent, one warning (`LogAssert`); enter, leave, call again → one more warning.
- **AC No allocation**: each sender's second call wrapped in `Is.Not.AllocatingGCMemory()`.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientRequestSenders_tests.cs` — must exist and pass

**Status**: [x] Created, 22 tests passing (suite !Database 10081/10081, 2026-12-04)

---

## Dependencies

- Depends on: Story 001 (Complete), Story 014 (`LocalEntityId` on the session)
- Unlocks: Story 006 (reads `ClientTargetSelection`), Story 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 7/7 passing (all automated, `ClientRequestSenders_tests.cs` 22 tests)
**Deviations** (advisory, accepted):
- Delivery: `ZoneClientDelivery.ForMessageType` returns a Client enum (`ZoneClientDeliveryClass`) rather than NGO's `NetworkDelivery`, mapped in `NgoZoneClientTransport`, so the function is tested without NGO. It reads the channel from the routing entry; Heartbeat is unreliable explicitly.
- Code review: a sender also warns once per entry when the session refuses while Entered (no local id, body > 64 bytes).
- Files outside the list: `IZoneClientTransport.cs` (delivery parameter), `ClientRequestChannel.cs` (shared send + warning helper), `AssemblyBoundaryLists.cs` (+1 type).
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/ClientRequestSenders_tests.cs`
**Code Review**: Complete (`/code-review` 2026-12-04, fixes applied)
