# Story 011: Client Chat State and Local Cooldown Line (OQ-PCP-1)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/party-chat.md` (CR-PC-1); `design/ux/party-chat-panel.md` Gap A / OQ-PCP-1; `design/ux/action-bar.md` (cooldown chat line, `ILocalChatLineSink`)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (shared client state behind Foundation interfaces)
**ADR Decision Summary**: One client chat state (buffer, own-line states, matching) that the chat panel will read and the action bar writes local lines into.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#; time through an injected clock.

**Control Manifest Rules (this layer)**:
- Required: implements `ILocalChatLineSink`; buffer size `CHAT_HISTORY_DISPLAY_COUNT` (50)
- Forbidden: sending chat from this story (the chat panel epic owns compose / send)

---

## Acceptance Criteria

- [ ] **Buffer**: `PartyChatMessage` (0xE192) appends a line (sender entity id, server-sourced name, text); the buffer keeps the newest 50 (`CHAT_HISTORY_DISPLAY_COUNT`), dropping the oldest.
- [ ] **Local line**: `ILocalChatLineSink.AddLocalLine(text)` appends a local-only line of the new "cooldown" type (OQ-PCP-1); it is never sent.
- [ ] **Own lines**: the state can hold an own line as sending → sent (matched by its echo) or failed with a reason (`PartyChatRejected` 0xE193, `PartyChatThrottled` 0xE194, or the 10 s no-echo timeout), per `party-chat-panel.md` "The player's own line". The matching rule is settled at readiness.
- [ ] **Party end**: when the party state (story 010) leaves a party, the buffer is cleared.
- [ ] **Change event**: one notification per drain or local add that changed the buffer.

---

## Implementation Notes

- The own-line "sending" entry is created by the chat panel's send path (future epic); this story only provides the state and its transitions.

---

## Out of Scope

- The chat panel screen and compose / send (its own epic). Throttle constants on the client (OQ-PCP-2).

---

## QA Test Cases

- **AC Buffer**: 51 messages → 50 kept, the first dropped.
- **AC Local line**: add → present, type cooldown, no send.
- **AC Own lines**: sending + echo → sent; sending + rejection → failed with reason; sending + 10 s no echo → failed (timeout).
- **AC Party end**: party → solo → buffer empty.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientChatState_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 010
- Unlocks: Story 012
