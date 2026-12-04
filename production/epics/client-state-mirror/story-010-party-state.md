# Story 010: Client Party State (OQ-PP-4)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/party-system.md`; `design/ux/party-panel.md` Gap D / OQ-PP-4; `design/ux/invite-banner.md` OQ-IB-9; `design/ux/action-bar.md` (solo → toast, party → chat line)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (one shared client state behind a Foundation view)
**ADR Decision Summary**: One client party cache shared by the action bar, HUD frames, party panel and player card.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#; HP updates up to 20 Hz — no allocation per update.

**Control Manifest Rules (this layer)**:
- Required: one shared instance; `ILocalPartyView.IsInParty` implemented from it
- Forbidden: per-screen party caches

---

## Acceptance Criteria

*From `party-panel.md` Gap D: the latest `PartyStateUpdate` (with the stale check) and member HP by `entityId`; the Ghost receipt stamps; the pending invite (id → asked name).*

- [ ] **State**: `PartyStateUpdate` (0xE170) replaces the cached party when its `SequenceId` is newer for the same `PartyId` (stale check; settle the rule for a new `PartyId` at readiness); `IsInParty` = not `IsSoloParty` and member count > 1 (confirm against the GDD).
- [ ] **Disband**: `PartyDisbanded` (0xE171) clears the party (`IsInParty` false).
- [ ] **HP**: `PartyMemberHealthUpdate` (0x0305) stores HP / MP by entity id for current members; updates for non-members are ignored.
- [ ] **Ghost stamps**: the receipt time of a member's Ghost flag is recorded (for the panel's grace rule).
- [ ] **Pending invite**: `PartyInviteReceived` (0xE173) stores the pending invite (id → asked name); `PartyInviteResult` (0xE177) / a response clears it.
- [ ] **Change event**: one change notification per drain that changed the party (for later presenters).
- [ ] **Zone entry**: reset on entry / reconnect.

---

## Implementation Notes

- TD-119 (ghost status never fires in a live zone) is out of scope; the cache records what arrives.

---

## Out of Scope

- Party panel, invite banner, HUD party frames (their own epics). TD-119.

---

## QA Test Cases

- **AC State**: seq 5 then seq 4 → seq 5 kept; solo party → `IsInParty` false; 3 members → true.
- **AC Disband**: → false, members empty.
- **AC HP**: member update → stored; non-member → ignored; 1,000 updates → no GC allocation (or documented check).
- **AC Pending invite**: received → stored; result → cleared.
- **AC Zone entry**: reset.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ClientPartyState_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001
- Unlocks: Stories 011, 012
