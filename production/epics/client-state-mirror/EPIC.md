# Epic: Client State Mirror

> **Layer**: Presentation (Client side, plus one server fix)
> **GDD**: design/gdd/combat-ui.md (TR-cui-010). No GDD of its own: split out of the Combat UI epic (user decision 2026-11-30)
> **Architecture Module**: `IronGrind.Client` (`src/Client/`), behind the read-only views and request senders declared in `IronGrind.Foundation` (ADR-012)
> **Status**: Complete (2026-12-09; all 14 stories Complete)
> **Stories**: 13 (written 2026-12-04) — see Stories below

## Overview

The client presenters (action bar today; HUD, party panel, chat panel and death overlay later) read the local player's state only through read-only view interfaces in Foundation (`ILocalPlayerStatsView`, `ILocalPlayerLevelingView`, `ILocalActionBarView`, `ILocalAutoAttackView`, `ILocalDeathStateView`, `ILocalPartyView`, `ILocalPotionStateView`, `ILocalResourceView`, `ILocalSkillStateView`, `ILocalTargetView`, `ILocalChatLineSink`). Today only DevHarness fakes implement them, and `ClientZoneSession` handles only three message types (`ZoneStateSnapshotFragment`, `ZoneFullResponse`, `ZoneSessionEnded`) and drops all the others. This epic builds the client mirror: a message dispatch from the zone session, one mirror per view filled first from the snapshot and then from the server's event messages, the client request senders the action bar uses, and the server fix that lets bag changes reach the client (TD-118). It ends with a client bootstrap scene that connects a real client to a local zone server, where the Combat UI checks deferred to TD-127 are run.

## Scope

1. **Client message dispatch**: route every server→client message type that is not a session message from `ClientZoneSession` to the mirrors. Handlers enqueue and the consumers drain them on the main thread (ADR-008). Zone-wide messages that arrive before `SessionReady` are dropped or held (ADR-015).
2. **Mirrors** implementing the Foundation views: stats and resources, leveling, skills (cooldowns, unlocks, snapshot), potions (stock, client timers from Combat UI story 005), action-bar layout, auto-attack, target, the shared local dead state (OQ-DO-3), the shared party state (OQ-PP-4, OQ-IB-9), and chat state with the local cooldown line (OQ-PCP-1).
3. **Client request senders**: the client implementations of the Foundation request interfaces the bar uses (skill use, potion use, auto-attack toggle, layout edit), sending over the zone transport.
4. **TD-118 (server)**: build `OwnerInventorySyncSender` (with its `IOwnerInventorySyncHold`) in `ZoneServerComposition` so `InventorySlotUpdate` (0xE120) reaches the owning client; add the slot-update assertions to `ConsumableUse_EndToEnd_tests` AC-1 and the NPC Shop end-to-end test.
5. **Client bootstrap scene**: session + dispatch + mirrors + senders + `SkillBarPresenter` against a local zone server; run the TD-127 end-to-end checks there.

Out of scope: the HUD, party panel, chat panel, death overlay and invite banner screens (their own epics), the outgoing party invite queue and its request senders (party panel epic; story 010 readiness 2026-12-04), TD-119 (zone slot ghost state), client prediction, the iOS build (TD-122 / TD-124).

## Governing ADRs

| ADR | Decision Summary | Engine Risk |
|-----|-----------------|-------------|
| ADR-012: Server / client assembly boundary | Presenters read only Foundation view interfaces; the mirror that fills them is Client code; actions go out through Foundation request interfaces | LOW |
| ADR-004: Networking library (NGO) | Netcode for GameObjects 2.13.3 transport and custom messaging | MEDIUM |
| ADR-008: Combat UI framework | NGO handlers enqueue; the presenter drains in `Update()` | MEDIUM |
| ADR-010: Event messaging architecture | Server state and event messages the mirror consumes | LOW |
| ADR-015: Cross-zone message relay | Clients join the zone outbox before `SessionReady`; zone-wide handlers tolerate early arrival | LOW |

## GDD Requirements

| TR-ID | Requirement | ADR Coverage |
|-------|-------------|--------------|
| TR-cui-010 | Client prerequisites (action-bar.md OQ-AB-4): Consumable Use client timers + prediction (done in Combat UI story 005), shared client dead state (OQ-DO-3), client party state (OQ-PP-4), client chat state + local cooldown line (OQ-PCP-1), bag stock from pickups and purchases (TD-118) | ADR-012 ✅ |

OQ-DO-3 and OQ-PP-4 say "ADR if needed". No new ADR was written at epic creation (ADR-012 sets out the pattern); write one if a story hits a design choice ADR-012 does not settle.

## Related Tech Debt

- **TD-118** (P1): fixed in this epic (scope item 4).
- **TD-127** (P2): the Combat UI end-to-end checks; run in the bootstrap scene (scope item 5). The iOS-only rows stay with TD-122 / TD-124.

## Stories

| # | Story | Type | Status | ADR |
|---|-------|------|--------|-----|
| 001 | [Client message dispatch](story-001-client-message-dispatch.md) | Logic | Complete (2026-12-04) | ADR-004, ADR-008, ADR-015 |
| 002 | [Self-resource message (HP / MP to the owning client)](story-002-self-resource-message.md) | Integration | Complete (2026-12-04) | ADR-004, ADR-010 |
| 003 | [Zone inventory sync (TD-118)](story-003-zone-inventory-sync.md) | Integration | Complete (2026-12-04) | ADR-010, ADR-001 |
| 004 | [Client request senders](story-004-client-request-senders.md) | Logic | Complete (2026-12-04) | ADR-012, ADR-004 |
| 005 | [Client skill and item catalog](story-005-client-skill-item-catalog.md) | Logic | Complete (2026-12-04) | ADR-012 |
| 006 | [Resource, target and auto-attack mirrors](story-006-resource-target-autoattack-mirrors.md) | Logic | Complete (2026-12-04) | ADR-012, ADR-008 |
| 007 | [Skill state and action-bar layout mirrors](story-007-skill-layout-mirrors.md) | Logic | Complete (2026-12-04) | ADR-012, ADR-008 |
| 008 | [Inventory and potion mirror](story-008-inventory-potion-mirror.md) | Logic | Complete (2026-12-04) | ADR-012, ADR-008 |
| 009 | [Local dead state (OQ-DO-3)](story-009-local-dead-state.md) | Logic | Complete (2026-12-04) | ADR-012 |
| 010 | [Client party state (OQ-PP-4)](story-010-party-state.md) | Logic | Complete (2026-12-04) | ADR-012 |
| 011 | [Client chat state and local cooldown line (OQ-PCP-1)](story-011-chat-state.md) | Logic | Complete (2026-12-09) | ADR-012 |
| 012 | [Client composition and bootstrap scene](story-012-client-composition-bootstrap.md) | Integration | Complete (2026-12-09) | ADR-012, ADR-016 |
| 013 | [Combat UI end-to-end checks (TD-127)](story-013-td127-end-to-end-run.md) | Integration | Complete (2026-12-09) | ADR-008, ADR-012 |
| 014 | [Local player identity message (client's own entity id)](story-014-local-player-identity.md) | Integration | Complete (2026-12-04) | ADR-004, ADR-012 |

*Story 014 added 2026-12-04 (story 004 readiness, user decision): no message told the client its own entity id, which every request envelope needs; 014 must land before 004 and 006.* *Created 2026-12-04 (`/create-stories`, lean — QL-STORY-READY skipped). User decision 2026-12-04: the client gets its own MP through a new self-resource message (story 002); stats and leveling views stay out of this epic. Open at readiness: story 002 id / delivery class; story 005 move `SkillDatabase` types to Foundation vs. a Foundation read interface.*

## Definition of Done

This epic is complete when:
- All stories are implemented, reviewed, and closed via `/story-done`
- Every Foundation `ILocal*View` has a Client mirror filled from server messages, and the bar's request interfaces have Client senders
- TD-118 is closed, with the end-to-end assertions in place
- The TD-127 checks that do not need a device pass in the bootstrap scene, or are logged as tech debt
- All Logic and Integration stories have passing test files in `tests/`
- All UI stories have evidence docs with sign-off in `production/qa/evidence/`

## Next Step

Epic complete (2026-12-09). Story 013's run narrowed TD-127 to the rows that need client movement (real Stab on a mob, AC-CUI-21) or a device (AC-AB-02, AC-CUI-17), and logged TD-131 (bar Locked while reconnecting; Combat UI OQ-CUI-8) and TD-132 (server frees a dropped session only after its heartbeat timeout). Next on the post-auth roadmap: client movement + entities with TD-107 / TD-119.

*Created 2026-12-04 (`/create-epics`, lean — PR-EPIC skipped).*
