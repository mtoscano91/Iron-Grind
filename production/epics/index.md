# Epics Index

Last Updated: 2026-12-10
Engine: Unity 6.3 LTS (6000.3)
Control Manifest Version: 2026-11-06

| Epic | Layer | System | GDD | Stories | Status |
|------|-------|--------|-----|---------|--------|
| [Character Stats](character-stats/EPIC.md) | Foundation | Character Stats | design/gdd/character-stats.md | 8 stories (001-008 Complete) | Complete |
| [Item Database](item-database/EPIC.md) | Foundation | Item Database | design/gdd/item-database.md | 4 stories (001-004), all Complete | Complete |
| [Currency System](currency-system/EPIC.md) | Foundation | Currency System | design/gdd/currency-system.md | 8 stories (001-008), 8 Complete | Complete (2026-11-25: Story 008 GoldSyncEvent outbound delivery done; MCR-4 forced delivery still to be written, TD-116) |
| [Networking Core](networking-core/EPIC.md) | Foundation | Networking Core (+ 10 sub-contracts) | design/gdd/networking-core.md | 45 stories (001-045), all Complete (045, the zone server host and local verification, 2026-10-22); the Linux IL2CPP headless-build engine-risk gate is still open | Stories Complete |
| [Authentication](authentication/EPIC.md) | Core | Authentication | design/gdd/authentication.md | 17 stories (001-016 Complete; 017 waits for TD-100 and TD-101) | In Progress |
| [Gateway](gateway/EPIC.md) | Core | Gateway process (routing, zone link, account map, zone launcher) | design/gdd/zone-instancing.md, design/gdd/authentication.md | 12 stories (2026-11-09), all Complete (2026-11-11) | Complete — TD-100, TD-101 open before Authentication Story 017 |
| [Damage Calculation](damage-calculation/EPIC.md) | Core | Damage Calculation | design/gdd/damage-calculation.md | 7 stories (001-006 Complete; 007 Blocked on the client build pipeline) | In Progress |
| [Leveling System](leveling-system/EPIC.md) | Core | Leveling System | design/gdd/leveling-system.md | 16 stories (001-016 Complete) | Complete |
| [Inventory System](inventory-system/EPIC.md) | Core | Inventory System | design/gdd/inventory-system.md | 12 stories (001-012 Complete) | Complete |
| [Loot Table System](loot-table-system/EPIC.md) | Core | Loot Table System | design/gdd/loot-table-system.md | 15 stories (001-015 Complete) | Complete |
| [Status Effects / Buffs](status-effects/EPIC.md) | Core | Status Effects | design/gdd/status-effects.md | 9 stories (001-009), all Complete (009 on 2026-10-29); TR-se-006 (client buff display) deferred | Complete |
| [Equipment System](equipment-system/EPIC.md) | Core | Equipment System | design/gdd/equipment-system.md | 9 stories (001-009 written 2026-10-26): 9 Complete (001-008 on 2026-10-26, 009 on 2026-10-28) | Complete — unblocks Character Persistence Story 005 |
| [Zone Instancing](zone-instancing/EPIC.md) | Core | Zone Instancing (zone-process side) | design/gdd/zone-instancing.md | 14 stories (001-014, written 2026-10-22), all Complete (2026-10-26) | Complete — routing ACs (AC-ZI-1, 2, 3, 16, 19, 20) move with the gateway work (Gateway epic, 2026-11-09) |
| [Character Persistence](character-persistence/EPIC.md) | Core | Character Persistence | design/gdd/character-persistence.md | 20 stories (001-016 written 2026-10-12, 017 added 2026-10-16, 018-020 added 2026-11-04): 20 Complete (last 020 on 2026-11-04); DoD open: ADR-006 Verification 1–3, AC-CP-27/28/29 | In Progress |
| [Movement System](movement-system/EPIC.md) | Core | Movement System | design/gdd/movement-system.md | 13 stories (001-013 written 2026-10-29; server 001-009, client 010-013): 13 Complete | Complete |
| [Hit Detection](hit-detection/EPIC.md) | Core | Hit Detection | design/gdd/hit-detection.md | 4 stories (001-004), all Complete (2026-10-30) | Complete |
| [Auto-Attack Combat](auto-attack-combat/EPIC.md) | Core | Auto-Attack Combat | design/gdd/auto-attack-combat.md | 9 stories (001-009 written 2026-10-30): 9 Complete | Complete |
| [Skill System](skill-system/EPIC.md) | Core | Skill System | design/gdd/skill-system.md | 13 stories (001-012 written 2026-11-02, 013 added): 13 Complete (last 013 on 2026-11-04) | Complete |
| [Navigation / Pathfinding](navigation-pathfinding/EPIC.md) | Core | Navigation / Pathfinding | design/gdd/navigation-pathfinding.md | 11 stories (001-011 written 2026-11-12), all Complete (2026-11-13) | Complete |
| [Enhancement System](enhancement-system/EPIC.md) | Feature | Enhancement System | design/gdd/enhancement-system.md | 16 stories (001-016 Complete); DoD open: AC-ENH-2 and the other deferred criteria | In Progress |
| [Enemy AI](enemy-ai/EPIC.md) | Feature | Enemy AI | design/gdd/enemy-ai.md | 14 stories (001-014 written 2026-11-13): 14 Complete | Complete |
| [Mob Spawning](mob-spawning/EPIC.md) | Feature | Mob Spawning | design/gdd/mob-spawning.md | 8 stories (001-008 written 2026-11-16): 8 Complete | Complete (2026-11-17) |
| [Death & Respawn](death-and-respawn/EPIC.md) | Feature | Death & Respawn | design/gdd/death-and-respawn.md | 10 stories (001-009 written 2026-11-17, 010 added 2026-11-18), 10 Complete | Complete (2026-11-18) — server only; party ACs to the Party System epic (seam here), client visuals to presentation |
| [Party System](party-system/EPIC.md) | Feature | Party System | design/gdd/party-system.md | 12 stories (written 2026-11-18), 12 Complete | Complete (2026-11-19) — server only, zone-local parties at MVP (ADR-010 note 2026-11-18); party UI to presentation; Party Chat later |
| [NPC Shop](npc-shop/EPIC.md) | Feature | NPC Shop | design/gdd/npc-shop.md | 10 stories (written 2026-11-19), 10 Complete | Complete (2026-11-25) — server only; town hub is a zone data flag (D1); no `PendingSell` (ADR-001 note); shop UI to presentation |
| [Consumable Use](consumable-use/EPIC.md) | Feature | Consumable Use System | design/gdd/consumable-use-system.md | 7 stories (written 2026-11-26), 7 Complete | Complete (2026-11-26) — server only; hotbar, its save/load and client predict to presentation (D1, D2); dedup cleared on zone entry instead of lastSeenUseItemRequestId (D3) |
| [Party Chat](party-chat/EPIC.md) | Feature | Party Chat | design/gdd/party-chat.md | 7 stories (written 2026-11-26), 7 Complete | Complete (2026-11-26) — server only; chat panel and client pending/confirmed display to presentation after `/ux-design` (D1); AC-PC-3c end to end waits for TD-119 (D2) |
| [Combat UI](combat-ui/EPIC.md) | Presentation | Combat UI (action bar) | design/gdd/combat-ui.md (+ design/ux/action-bar.md, quick spec action-bar-layout-save) | 10 stories (written 2026-11-30; 007b split 2026-12-02), 10 Complete | Complete (2026-12-03, with deferrals: TD-126, TD-127) |
| [Client State Mirror](client-state-mirror/EPIC.md) | Presentation | Client State Mirror (client message dispatch, view mirrors, request senders; + TD-118 server fix) | design/gdd/combat-ui.md TR-cui-010 (split out of Combat UI 2026-11-30) | 14 stories (001-013 written 2026-12-04; 014 local player identity added at story 004 readiness): all 14 Complete (013 2026-12-09) | Complete (2026-12-09) |
| [Entity Display](entity-display/EPIC.md) | Presentation | Entity Display (client entity registry, position receive, entity views, camera, movement intent sender; + server mob lifecycle messages and EntityHealthUpdate producer, TD-128) | design/quick-specs/mob-lifecycle-messages-2026-12-10.md (+ movement-system.md CR-MOV-3/6, ADR-017) | 10 stories (001-010 written 2026-12-10), 10 Complete | Complete (2026-12-11) |

## Notes

- **TR registry**: `docs/architecture/tr-registry.yaml` is empty — no per-TR IDs have been minted. Populate before running `/story-readiness` checks on any story in these epics.
- **architecture.md stale**: Foundation module table still shows `⚠️` markers for ADR-009 and ADR-010, which were accepted 2026-06-27. Update `docs/architecture/architecture.md` Foundation module table entries.
- **Damage Calculation epic has a real, GDD-stated architecture gap**: the GDD's own Core Rules text requires an ADR for the `ServerLogic.asmdef` server/client assembly boundary before implementation begins — this is not yet written. Run `/architecture-decision` before starting Damage Calculation Story 001. **Resolved 2026-10-08**: ADR-012 (Server/Client Assembly Boundary) is Accepted; Story 006 (first move and boundary test) is Ready and Story 007 (client-binary scan) waits for a client build pipeline.
- **Authentication epic has a partial architecture gap**: CR-AUTH-4's standalone .NET sidecar/IPC process has no Accepted ADR, and its two primitive GDDs (`auth-wire-messages.md`, `auth-sidecar-ipc.md`) are still Draft. Only the sidecar-boundary stories are affected — the AccountID/credential-contract stories are not blocked.
- **Core layer epics now created**: Leveling, Inventory, and Loot Table appear in the Foundation module table of `architecture.md` but are classified as Core layer in `systems-index.md` (authoritative) — resolved by creating them here as Core-layer epics, per that authoritative classification.
- **Equipment and Enhancement epics created 2026-10-07**: the two systems are mutually dependent (Equipment consumes `IEnhancementBonusProvider`; Enhancement relies on Equipment to store the level while equipped). Enhancement was created ahead of the gate its GDD states ("before `/create-epics`": OQ-ENH-7, TD-046) by user decision, so its formula and bonus-provider stories can be planned with Equipment; its attempt-path stories stay Blocked until both gates close.

## Layer Coverage

| Layer | Epics Created | Remaining |
|-------|--------------|-----------|
| Foundation | 4 / 4 (all Complete) | — |
| Core | 14 created (Equipment added 2026-10-07, Character Persistence 2026-10-12, Movement 2026-10-29, Hit Detection 2026-10-30, Auto-Attack Combat 2026-10-30, Skill System 2026-11-02, Navigation / Pathfinding 2026-11-12) | Combat-loop Gameplay epics decided 2026-11-12 (see Navigation EPIC.md Decisions): Enemy AI created 2026-11-13, Mob Spawning 2026-11-16 (Feature rows); Death & Respawn 2026-11-17 |
| Feature | 3 (Enhancement, created 2026-10-07 ahead of its two gates; Enemy AI 2026-11-13; Mob Spawning 2026-11-16) | Run `/create-epics layer: feature` for the rest after Core is nearly complete |
| Presentation | 3 (Combat UI, 2026-11-30; Client State Mirror, 2026-12-04; Entity Display, 2026-12-10) | HUD, Inventory UI, Enhancement UI and the other presentation systems — `/create-epics layer: presentation` |
