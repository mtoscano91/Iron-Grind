# Story 007: End-to-End Potion Use

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 3, Rule 5, EC-3 / EC-9 co-dependency
**Requirement**: `TR-cus-007` (end-to-end check)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-001 Amendment A1
**ADR Decision Summary**: The request travels client → guard chain → dispatcher → use service on the tick; replies go through the outbox on the R-OD priority path.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Uses the composed zone-server rig from NPC Shop Story 010 (real admission path, worker-thread write queue; pump sleeps 5 ms per tick as there).

**Control Manifest Rules (this layer)**:
- Required: test through the real admission path — no manual `MarkSessionReady` or ownership setup

---

## Acceptance Criteria

- [ ] **AC-1 Use**: an admitted player with HP below max and HP Small in the bag sends `UseItemRequest` → receives `UseItemResult` with the restored HP (clamped) and the new total quantity, plus the bag sync for the slot; the stored-state view (inventory, HP) matches.
- [ ] **AC-2 Cooldown**: a second HP request before the cooldown expires → `UseItemRejected(RejectedOnCooldown)`, nothing consumed; an MP request in the same window succeeds.
- [ ] **AC-3 Duplicate**: resending the first request's `requestId` returns the same `UseItemResult` and consumes nothing.
- [ ] **AC-4 Reconnect (EC-3 / EC-9)**: with the HP cooldown active, the player reconnects to the same zone with its token → after reconnect the HP cooldown is 0 (a new HP request succeeds), and HP and bag match the server state (AC-CUS-18 server side).
- [ ] **AC-5 Bystander**: a second player in the zone receives no `UseItem*` message.
- [ ] **AC-6 Quiet**: no unexpected warnings or errors beyond the known rig noise (NPC Shop Story 010 D5 list, matched by tag and type).

---

## Implementation Notes

- Reuse the NPC Shop end-to-end rig and its `AssertQuiet(entries)` helper; place the new test beside it or under `tests/EditMode/ConsumableUse/`.
- Damage the player first through the stats API (or a test seam) so HP is below max.

---

## Out of Scope

- Client hotbar, predict and toasts (presentation, epic D1).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: HP 100 / max, HP Small ×3 → result HP 180, quantity 2, slot update received.
- **AC-2**: second HP within cooldown → rejection; MP Small → result.
- **AC-3**: resend first id → byte-equal result, quantity still 2.
- **AC-4**: reconnect with token → HP Small accepted at once; HP and bag equal to server state.
- **AC-5**: bystander inbox has no UseItem types.
- **AC-6**: `AssertQuiet` passes.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_EndToEnd_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 006
- Unlocks: None (epic complete)
