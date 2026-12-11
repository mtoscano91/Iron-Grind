using System;
using System.Collections.Generic;

namespace IronGrind.Networking
{
    /// <summary>
    /// The unified MCR-2/CCR-3 message-routing table (Story 025) — the single authoritative data
    /// structure every message-sending call site must consult for a <c>MessageTypeID</c>'s pillar
    /// tag(s), delivery guarantee/channel, direction, and delivery context. Do not hardcode a channel
    /// choice for any message type anywhere else in the codebase; add or look up a row here instead.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Scope of the current table (Out of Scope per Story 025):</b> this registry contains one row
    /// per <c>MessageTypeID</c> that already exists as a concrete schema class in
    /// <c>src/Foundation/Networking/WireProtocol/</c> today — <see cref="HeartbeatMessage"/>,
    /// <see cref="DamageEvent"/>, <see cref="CycleTimerBroadcast"/>, <see cref="EntityPositionUpdate"/>,
    /// <see cref="GoldSyncEvent"/>, and <see cref="MovementIntentMessage"/> (and the other rows below). Every other message named in <c>networking-message-criticality.md</c>
    /// / <c>networking-channel-contract.md</c> (e.g. <c>RttProbe</c>/<c>RttProbeEcho</c>,
    /// <c>SessionHandshake</c>, <c>KillEvent</c>, <c>LootBidUpdate</c>, ...) belongs to a system not yet
    /// implemented in this codebase — its owning story adds a row here when its schema class is
    /// written, per this document's own MCR-2 rule ("a new message requires a row here before its
    /// schema is accepted").
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// MessageRoutingResult result = MessageRoutingRegistry.ValidateAndRoute(
    ///     DamageEvent.MessageTypeId, isDevelopmentBuild: BuildConfiguration.IsDevelopmentBuild);
    /// // result.WasClassified == true, result.RoutedChannel == NetworkChannel.ReliableUnordered
    /// </code>
    /// </example>
    public static class MessageRoutingRegistry
    {
        private static readonly Dictionary<ushort, MessageRoutingEntry> _entries = BuildEntries();

        /// <summary>Every row currently in the registry, in no particular order.</summary>
        public static IReadOnlyCollection<MessageRoutingEntry> AllEntries => _entries.Values;

        /// <summary>Looks up the registry row for <paramref name="messageTypeId"/>, if one exists.</summary>
        public static bool TryGetEntry(ushort messageTypeId, out MessageRoutingEntry entry)
            => _entries.TryGetValue(messageTypeId, out entry);

        private static Dictionary<ushort, MessageRoutingEntry> BuildEntries()
        {
            var map = new Dictionary<ushort, MessageRoutingEntry>();

            void Add(MessageRoutingEntry entry) => map.Add(entry.MessageTypeId, entry);

            Add(new MessageRoutingEntry(
                messageTypeId: HeartbeatMessage.MessageTypeId,
                messageName: nameof(HeartbeatMessage),
                pillars: DesignPillar.Infrastructure,
                channel: NetworkChannel.Unreliable,
                direction: MessageDirection.ClientToServer,
                deliveryContext: MessageDeliveryContext.Standalone,
                isMcr3Exception: false,
                rationale: "Keepalive; dropped heartbeat self-corrects on the next one (MCR-2, CR-NET-7.10)."));

            Add(new MessageRoutingEntry(
                messageTypeId: MovementIntentMessage.MessageTypeId,
                messageName: nameof(MovementIntentMessage),
                pillars: DesignPillar.Infrastructure,
                channel: NetworkChannel.Unreliable,
                direction: MessageDirection.ClientToServer,
                deliveryContext: MessageDeliveryContext.Standalone,
                isMcr3Exception: false,
                rationale: "Per-tick movement intent; a dropped message self-corrects next tick (MCR-2, CR-MOV-10)."));

            Add(new MessageRoutingEntry(
                messageTypeId: DamageEvent.MessageTypeId,
                messageName: nameof(DamageEvent),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToAllZoneClients,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Cosmetic for non-attacker clients; best-effort, high-frequency (MCR-2). Distinct from SelfDamageEvent (R-OD, sent by Auto-Attack Combat Story 007)."));

            Add(new MessageRoutingEntry(
                messageTypeId: CycleTimerBroadcast.MessageTypeId,
                messageName: nameof(CycleTimerBroadcast),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.Unreliable,
                direction: MessageDirection.ServerToAllZoneClients,
                deliveryContext: MessageDeliveryContext.CycleBroadcastPacket,
                isMcr3Exception: false,
                rationale: "Fresh value every tick; client interpolates for up to 3 lost packets (MCR-2, MCR-5a)."));

            Add(new MessageRoutingEntry(
                messageTypeId: EntityPositionUpdate.MessageTypeId,
                messageName: nameof(EntityPositionUpdate),
                pillars: DesignPillar.SocialSignals,
                channel: NetworkChannel.Unreliable,
                direction: MessageDirection.ServerToAllZoneClients,
                deliveryContext: MessageDeliveryContext.PositionPacket,
                isMcr3Exception: false,
                rationale: "Position self-corrects every tick; clients interpolate stale values (MCR-2)."));

            Add(new MessageRoutingEntry(
                messageTypeId: GoldSyncEvent.MessageTypeId,
                messageName: nameof(GoldSyncEvent),
                pillars: DesignPillar.EarnedPower,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: true,
                rationale: "MCR-3 exception: version-based self-correction on next tick; the ultimate economic outcome is " +
                           "guaranteed by a forced standalone R-OD GoldSyncEvent after GOLD_MAX_CONSECUTIVE_DROP consecutive " +
                           "drops (MCR-4) — the R-U copy itself carries no unrecoverable economic authority."));

            Add(new MessageRoutingEntry(
                messageTypeId: HitCheckResult.MessageTypeId,
                messageName: nameof(HitCheckResult),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Hit/miss cue for the player involved; low priority, a dropped result loses that swing's cue only " +
                           "(MCR-2, CR-HD-10). For monster attacks the defender is the owner of their own entity."));

            Add(new MessageRoutingEntry(
                messageTypeId: AutoFaceEvent.MessageTypeId,
                messageName: nameof(AutoFaceEvent),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToAllZoneClients,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Facing snap cue for the whole zone (CR-HD-7, AC-HD-18); the authoritative facing lives in the " +
                           "movement state, so a dropped event loses one visual snap only (MCR-2)."));

            // Skill System Story 009: cast outcome and cooldown, both R-U batch sub-messages (0x0309, 0x030A).
            Add(new MessageRoutingEntry(
                messageTypeId: SkillCastResult.MessageTypeId,
                messageName: nameof(SkillCastResult),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToRelevantClients,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Cast outcome (skill-system.md CR-SK-9): rejected to the caster only, accepted to the caster and every " +
                           "client with the caster or target in its relevance set; damage and HP state are authoritative elsewhere, " +
                           "so a dropped result loses that cast's feedback only (MCR-2)."));

            Add(new MessageRoutingEntry(
                messageTypeId: SkillCooldownUpdate.MessageTypeId,
                messageName: nameof(SkillCooldownUpdate),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Caster-only absolute cooldown expiry with an accepted cast or an OnCooldown rejection (CR-SK-12, " +
                           "CR-SK-23); the server enforces cooldowns, and the next cast or zone-join snapshot re-sends the value."));

            Add(new MessageRoutingEntry(
                messageTypeId: EntityHealthUpdate.MessageTypeId,
                messageName: nameof(EntityHealthUpdate),
                pillars: DesignPillar.RhythmMastery | DesignPillar.SocialSignals,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToRelevantClients,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Tactical combat feedback (Pillar 2) + party-visible health bar data (Pillar 3); self-corrects " +
                           "on next tick. Both tagged pillars independently require R-U, so max_guarantee is R-U with no " +
                           "MCR-3 exception needed. Relevance-filtered per networking-relevance-filter.md (Story 028)."));

            Add(new MessageRoutingEntry(
                messageTypeId: PartyMemberHealthUpdate.MessageTypeId,
                messageName: nameof(PartyMemberHealthUpdate),
                pillars: DesignPillar.EarnedPower | DesignPillar.SocialSignals,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: true,
                rationale: "CCR-3 direction is literally 'S→C (per-client for party)', not S→PARTY — each client " +
                           "receives its own tailored 0-3 entries about its own party's other members " +
                           "(RelevanceFilter.BuildHealthUpdateSubMessages), never a single payload broadcast " +
                           "verbatim to every party member (that is MessageDirection.ServerToParty's semantic, " +
                           "used by genuinely identical-content party broadcasts like LootBidUpdate). " +
                           "MCR-3 exception: party HP bars are fellowship-critical (Pillar 3); XP-eligibility/death-state " +
                           "ordering nominally implies Pillar 1's R-OD, but the authoritative death signal is " +
                           "GhostPromotionEvent (R-OD) — HP=0 here is only a precursor indicator, and HP data itself " +
                           "self-corrects on next tick, so the R-U copy carries no unrecoverable ordering authority."));

            // Client State Mirror Story 002: the owning player's own HP / MP (R-U batch sub-message 0x030B).
            Add(new MessageRoutingEntry(
                messageTypeId: SelfResourceUpdate.MessageTypeId,
                messageName: nameof(SelfResourceUpdate),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "The caster's own HP / MP for skill dimming and potion refusal (action-bar.md); absolute values " +
                           "self-correct on the next change, so a dropped update loses one refresh only (MCR-2); owning client only."));

            // Entity Display Story 004: the owning player's own authoritative position, every tick (R-U batch sub-message 0x030C).
            Add(new MessageRoutingEntry(
                messageTypeId: SelfPositionUpdate.MessageTypeId,
                messageName: nameof(SelfPositionUpdate),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableUnordered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.ReliableUnorderedBatch,
                isMcr3Exception: false,
                rationale: "Per-tick reconciliation anchor for the owning client (CR-CSP-7); R-U not U-U because it matters most " +
                           "under packet loss; absolute, so a dropped one is replaced by the next tick's (MCR-2); owning client only."));

            Add(new MessageRoutingEntry(
                messageTypeId: GoldSyncEventForcedDelivery.MessageTypeId,
                messageName: nameof(GoldSyncEventForcedDelivery),
                pillars: DesignPillar.EarnedPower,
                channel: NetworkChannel.ReliableOrdered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.PriorityPath,
                isMcr3Exception: false,
                rationale: "MCR-4's forced-delivery escalation of GoldSyncEvent after GOLD_MAX_CONSECUTIVE_DROP " +
                           "consecutive R-U overflow-drops (Story 026) — the same logical message as GoldSyncEvent, " +
                           "delivered via the R-OD priority path instead of the R-U batch. Channel is R-OD by MCR-4's " +
                           "own rule, not resolved via MCR-3 pillar-conflict logic, so no exception flag applies."));

            Add(new MessageRoutingEntry(
                messageTypeId: SelfDamageEvent.MessageTypeId,
                messageName: nameof(SelfDamageEvent),
                pillars: DesignPillar.RhythmMastery,
                channel: NetworkChannel.ReliableOrdered,
                direction: MessageDirection.ServerToOwningClient,
                deliveryContext: MessageDeliveryContext.PriorityPath,
                isMcr3Exception: false,
                rationale: "Direct feedback for the attacker's own successful timing window (Pillar 2); must arrive " +
                           "once, in order, sent only to the attacker's own client (Story 027). Single-pillar R-OD — " +
                           "no MCR-3 conflict to resolve."));

            Add(new MessageRoutingEntry(
                messageTypeId: SetTarget.MessageTypeId,
                messageName: nameof(SetTarget),
                pillars: DesignPillar.Infrastructure,
                channel: NetworkChannel.ReliableOrdered,
                direction: MessageDirection.ClientToServer,
                deliveryContext: MessageDeliveryContext.PriorityPath,
                isMcr3Exception: false,
                rationale: "Persistent server state change — updates the client's own EntityHealthUpdate " +
                           "relevance set (RFR-3a, networking-relevance-filter.md, Story 029). A dropped SetTarget " +
                           "leaves the target-slot EHU stale indefinitely; R-U channel drops are unacceptable for " +
                           "this persistent state change (MCR-2/CCR-3, P1). Single-pillar R-OD — no MCR-3 conflict " +
                           "to resolve. Row was missing from this registry despite being fully specified in both " +
                           "GDDs since OQ-RFR-2's resolution — first caught by this file's own AC-MCR-04 test, " +
                           "which had never actually been executed by the Unity Test Runner until this session."));

            // Enhancement Story 010: Enhancement and NPC interaction messages (all R-OD priority path;
            // criticality rows in networking-message-criticality.md, channel rows in networking-channel-contract.md).
            void AddPriority(ushort id, string name, DesignPillar pillars, MessageDirection direction, string rationale)
                => Add(new MessageRoutingEntry(id, name, pillars, NetworkChannel.ReliableOrdered, direction,
                    MessageDeliveryContext.PriorityPath, isMcr3Exception: false, rationale));

            AddPriority(EnhancementAttemptRequest.MessageTypeId, nameof(EnhancementAttemptRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Irreversible player action (TD-046); slot based; the GDD's ConfirmEnhancement.");
            AddPriority(EnhancementRequestReceived.MessageTypeId, nameof(EnhancementRequestReceived), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Acknowledgment of an irreversible action; cap-exempt (CR-NET-7.7).");
            AddPriority(EnhancementAttemptResultMessage.MessageTypeId, nameof(EnhancementAttemptResultMessage), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Wire name EnhancementAttemptResult. Permanent item change or the rejection that releases the waiting client; cap-exempt (CR-NET-7.7).");
            AddPriority(ServerBroadcast_Enhancement9.MessageTypeId, nameof(ServerBroadcast_Enhancement9), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "One-time social signal to every connected client; a missed broadcast is never repeated. Not cap-exempt. " +
                "Scope is every connected client in every zone, not only the sender's zone (CCR-3 qualifier on S→ALL); " +
                "the sender (Enhancement Story 015) must not scope it to one zone.");
            AddPriority(CancelEnhancement.MessageTypeId, nameof(CancelEnhancement), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Selection cancel; no response, no state change; R-OD so it cannot overtake an EnhancementAttemptRequest.");
            AddPriority(EnhancementPreviewRequest.MessageTypeId, nameof(EnhancementPreviewRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Read-only probability query; must arrive before the player may confirm (UI-ENH-5).");
            AddPriority(EnhancementStateUpdate.MessageTypeId, nameof(EnhancementStateUpdate), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Success and destruction probabilities shown before an irreversible action.");
            AddPriority(EnhancementPreviewRejected.MessageTypeId, nameof(EnhancementPreviewRejected), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Preview rejection; must arrive to clear a selection the server considers invalid.");
            AddPriority(OpenNPCInteraction.MessageTypeId, nameof(OpenNPCInteraction), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Initiates an economic session; must reach the server to set NPCInteractionActive.");
            AddPriority(CloseNPCInteraction.MessageTypeId, nameof(CloseNPCInteraction), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Voluntary session close; fire-and-forget.");
            AddPriority(NPCInteractionOpened.MessageTypeId, nameof(NPCInteractionOpened), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Session state signal; must arrive to open the shop window and start the client countdown.");
            AddPriority(RejectedNotInTownHub.MessageTypeId, nameof(RejectedNotInTownHub), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Session validation failure response to OpenNPCInteraction; releases the client's pending state.");

            // NPC Shop Story 003: buy / sell requests, results and the 10 shared-schema rejections, R-OD priority path
            // (not cap-exempt). 0xE180-0xE18D; the rejections release the client's pending transaction by requestId.
            AddPriority(BuyRequest.MessageTypeId, nameof(BuyRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Gold-for-item purchase (CR-SHOP-5); deduplicated on (charId, messageType, requestId) per ADR-001 A1.");
            AddPriority(BuyResult.MessageTypeId, nameof(BuyResult), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Purchase success with the authoritative gold balance; the client applies no balance change until it arrives.");
            AddPriority(SellRequest.MessageTypeId, nameof(SellRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Item-for-gold sale (CR-SHOP-7); deduplicated on (charId, messageType, requestId) per ADR-001 A1.");
            AddPriority(SellResult.MessageTypeId, nameof(SellResult), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Sale success with gold earned and the authoritative gold balance.");
            AddPriority(RejectedNoNPCSession.MessageTypeId, nameof(RejectedNoNPCSession), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: no open NPC session; releases the pending transaction.");
            AddPriority(RejectedInvalidQuantity.MessageTypeId, nameof(RejectedInvalidQuantity), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: quantity out of range; releases the pending transaction.");
            AddPriority(RejectedItemNotInCatalog.MessageTypeId, nameof(RejectedItemNotInCatalog), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: item not in the catalog; releases the pending transaction.");
            AddPriority(RejectedInsufficientFunds.MessageTypeId, nameof(RejectedInsufficientFunds), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: not enough gold; releases the pending transaction.");
            AddPriority(RejectedInventoryFull.MessageTypeId, nameof(RejectedInventoryFull), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: bag full, gold already refunded (ADR-001); releases the pending transaction.");
            AddPriority(RejectedRateLimited.MessageTypeId, nameof(RejectedRateLimited), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Shop rejection: request rate limit exceeded (ADR-001); releases the pending transaction.");
            AddPriority(RejectedInvalidSlot.MessageTypeId, nameof(RejectedInvalidSlot), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: slot index outside the bag; releases the pending transaction.");
            AddPriority(RejectedItemMismatch.MessageTypeId, nameof(RejectedItemMismatch), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: slot holds a different item (stale client view); releases the pending transaction.");
            AddPriority(RejectedSlotLocked.MessageTypeId, nameof(RejectedSlotLocked), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: slot locked; releases the pending transaction.");
            AddPriority(RejectedUnsellable.MessageTypeId, nameof(RejectedUnsellable), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Shop rejection: item has no sell price; releases the pending transaction.");

            // Consumable Use Story 001: UseItem request / result / rejection, 0xE18E-0xE190 (R-OD priority path).
            AddPriority(UseItemRequest.MessageTypeId, nameof(UseItemRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Consumable use request; server dedups on (charId, messageType, requestId) per ADR-001 A1.");
            AddPriority(UseItemResult.MessageTypeId, nameof(UseItemResult), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Consumable use success: authoritative HP/MP and total item count.");
            AddPriority(UseItemRejected.MessageTypeId, nameof(UseItemRejected), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Consumable use rejection; must arrive to release the client's predicted cooldown.");

            // Auto-Attack Combat Story 006: the auto-attack toggle, a persistent server state change (R-OD priority path).
            AddPriority(SetAutoAttack.MessageTypeId, nameof(SetAutoAttack), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Persistent server state change (auto-attack toggle, auto-attack-combat.md Rule 1); " +
                "a dropped or reordered toggle leaves server and client disagreeing, so R-U is unacceptable. Single-pillar R-OD.");

            // Inventory Story 012: owner bag sync (TD-046), R-OD priority path.
            AddPriority(InventorySlotUpdate.MessageTypeId, nameof(InventorySlotUpdate), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Owning client's authoritative bag view: absolute post-change state of each changed slot; a lost or reordered update leaves the bag wrong.");
            AddPriority(InventoryFullSync.MessageTypeId, nameof(InventoryFullSync), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Whole-bag replacement once per zone entry; must arrive before any InventorySlotUpdate of the session.");

            // Equipment Story 008: equip / unequip request and its owner result, R-OD priority path (not cap-exempt).
            AddPriority(EquipRequest.MessageTypeId, nameof(EquipRequest), DesignPillar.EarnedPower,
                MessageDirection.ClientToServer, "Persistent gear change (CR-EQS-13); itemId 0 unequips. Held during an irreversible write (ADR-014).");
            AddPriority(EquipResultMessage.MessageTypeId, nameof(EquipResultMessage), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Wire name EquipResult. Authoritative slot state after the request; a lost result leaves the client's equipment panel waiting or wrong.");

            // Equipment Story 009: zone-wide appearance update, R-OD priority path (not cap-exempt).
            AddPriority(AppearanceChangedEvent.MessageTypeId, nameof(AppearanceChangedEvent), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "Zone-wide appearance update; absolute flags byte; R-OD - a lost update leaves other players seeing stale gear. " +
                "Audience is this zone's clients only (CCR-3).");

            // Skill System Story 003: unlock notice to the owner, R-OD priority path (not cap-exempt). 0xE150-0xE15F reserved for the epic.
            AddPriority(SkillUnlockNotification.MessageTypeId, nameof(SkillUnlockNotification), DesignPillar.EarnedPower,
                MessageDirection.ServerToOwningClient, "Owner-only skill unlock (CR-SK-21); a lost notice leaves the HUD skill bar without the unlock animation and NEW badge.");

            // Skill System Story 010: cooldown snapshot to the joiner after SessionReady, R-OD priority path (not cap-exempt).
            AddPriority(SkillCooldownSnapshot.MessageTypeId, nameof(SkillCooldownSnapshot), DesignPillar.RhythmMastery,
                MessageDirection.ServerToOwningClient, "Owner-only cooldown state of all 10 skill slots on zone join (CR-SK-12); a lost snapshot leaves the HUD skill bar without the running cooldowns.");

            // Death & Respawn Story 005: death / respawn notices, R-OD priority path (not cap-exempt). 0xE160-0xE16F reserved for the epic.
            AddPriority(EntityDied.MessageTypeId, nameof(EntityDied), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "Zone-wide death notice, the dying player included (RFR-7); a lost notice leaves other clients showing a living character.");
            AddPriority(DeathStateEntered.MessageTypeId, nameof(DeathStateEntered), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Owner-only death state with the respawn countdown (CR-DR-6); a lost notice leaves the client without the death overlay.");
            AddPriority(EntityRespawned.MessageTypeId, nameof(EntityRespawned), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "Zone-wide respawn notice with the respawn position (CR-DR-13); a lost notice leaves other clients showing a dead character.");
            AddPriority(RespawnConfirmed.MessageTypeId, nameof(RespawnConfirmed), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Owner-only respawn confirmation (CR-DR-13); clears the death overlay.");

            // Party System Story 006: party messages, R-OD priority path (not cap-exempt). 0xE170-0xE17F reserved for the epic.
            AddPriority(PartyStateUpdate.MessageTypeId, nameof(PartyStateUpdate), DesignPillar.SocialSignals,
                MessageDirection.ServerToParty, "Full party snapshot on any membership change (CR-PS-3); a lost update leaves the party panel stale.");
            AddPriority(PartyDisbanded.MessageTypeId, nameof(PartyDisbanded), DesignPillar.SocialSignals,
                MessageDirection.ServerToParty, "Party disband notice (CR-PS-9); a lost notice leaves a dead party panel.");
            AddPriority(PartyInviteRequest.MessageTypeId, nameof(PartyInviteRequest), DesignPillar.SocialSignals,
                MessageDirection.ClientToServer, "Leader invite request (CR-PS-4); the failure answer is a PartyInviteResult.");
            AddPriority(PartyInviteReceived.MessageTypeId, nameof(PartyInviteReceived), DesignPillar.SocialSignals,
                MessageDirection.ServerToOwningClient, "Invite banner for the target (CR-PS-4); a lost invite is never seen.");
            AddPriority(PartyInviteResponse.MessageTypeId, nameof(PartyInviteResponse), DesignPillar.SocialSignals,
                MessageDirection.ClientToServer, "Accept or decline answer to an invite (CR-PS-4).");
            AddPriority(PartyLeaveRequest.MessageTypeId, nameof(PartyLeaveRequest), DesignPillar.SocialSignals,
                MessageDirection.ClientToServer, "Leave the sender's party; empty body, the party comes from SenderEntityID.");
            AddPriority(PartyDisbandRequest.MessageTypeId, nameof(PartyDisbandRequest), DesignPillar.SocialSignals,
                MessageDirection.ClientToServer, "Leader-only disband (CR-PS-9); empty body.");
            AddPriority(PartyInviteResult.MessageTypeId, nameof(PartyInviteResult), DesignPillar.SocialSignals,
                MessageDirection.ServerToOwningClient, "Invite or disband outcome code for the inviter or late accepter (Party System Story 006).");
            AddPriority(PartyXpIneligibleNotice.MessageTypeId, nameof(PartyXpIneligibleNotice), DesignPillar.SocialSignals,
                MessageDirection.ServerToOwningClient, "Owner-only notice that XP grants are suspended outside the level range (CR-PS-5).");

            // Party Chat Story 001: party chat request / relay / rejection / throttle notice, 0xE191-0xE194 (R-OD priority path, not cap-exempt).
            AddPriority(PartyChatRequest.MessageTypeId, nameof(PartyChatRequest), DesignPillar.SocialSignals,
                MessageDirection.ClientToServer, "Party chat line (CR-PC-1); body is chatText, up to 384 UTF-8 bytes.");
            AddPriority(PartyChatMessage.MessageTypeId, nameof(PartyChatMessage), DesignPillar.SocialSignals,
                MessageDirection.ServerToParty, "Chat relay, one send per eligible recipient including the sender echo (CR-PC-1 step 7).");
            AddPriority(PartyChatRejected.MessageTypeId, nameof(PartyChatRejected), DesignPillar.SocialSignals,
                MessageDirection.ServerToOwningClient, "Chat rejection with a PartyChatRejectedReason byte (CR-PC-3).");
            AddPriority(PartyChatThrottled.MessageTypeId, nameof(PartyChatThrottled), DesignPillar.SocialSignals,
                MessageDirection.ServerToOwningClient, "Spam throttle notice (CR-PC-4); empty body.");

            // Combat UI Story 001: action bar layout save, 0xE1A0-0xE1A1 (R-OD priority path, not cap-exempt).
            AddPriority(SetActionBarLayout.MessageTypeId, nameof(SetActionBarLayout), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Action bar layout save (quick spec action-bar-layout-save rule 1); full-state replace, no dedup. " +
                "A lost layout message leaves server and client disagreeing, so R-U is unacceptable. Single-pillar R-OD.");
            AddPriority(ActionBarLayoutMessage.MessageTypeId, nameof(ActionBarLayoutMessage), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Authoritative action bar layout push (wire name ActionBarLayout); full-state replace. " +
                "A lost layout message leaves server and client disagreeing, so R-U is unacceptable.");

            // Skill System Story 004: the cast request, U-U (dropped requests are not retransmitted; the client re-submits next beat).
            Add(new MessageRoutingEntry(
                messageTypeId: SkillCastRequest.MessageTypeId,
                messageName: nameof(SkillCastRequest),
                pillars: DesignPillar.Infrastructure,
                channel: NetworkChannel.Unreliable,
                direction: MessageDirection.ClientToServer,
                deliveryContext: MessageDeliveryContext.Standalone,
                isMcr3Exception: false,
                rationale: "Per-beat cast input; a dropped request is re-submitted by the client next beat (skill-system.md CR-SK-1, MCR-2)."));

            // Zone Instancing Story 006: zone join / session / snapshot messages, R-OD priority path.
            // MessageTypeIds 0xE130-0xE135 and 0xF000 are provisional (TD-011).
            AddPriority(ZoneFullResponse.MessageTypeId, nameof(ZoneFullResponse), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Join rejection; must arrive to release the client's pending join (CR-ZI-7). Provisional id (TD-011).");
            AddPriority(ZoneSnapshotRequest.MessageTypeId, nameof(ZoneSnapshotRequest), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Requests the zone snapshot (CR-ZI-9, snapshot retransmit after the reassembly timeout); a lost request leaves the client without zone state. Provisional id (TD-011).");
            AddPriority(ZoneSessionEnded.MessageTypeId, nameof(ZoneSessionEnded), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Session-ending signal with grace period (CR-ZI-9); must arrive once, in order. Provisional id (TD-011).");
            AddPriority(PlayerJoinedZone.MessageTypeId, nameof(PlayerJoinedZone), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "One-time social signal that a player appeared (CR-ZI-8 step 6). Audience is the joining player's own zone only, " +
                "unlike ServerBroadcast_Enhancement9 which reaches every connected client in every zone. Provisional id (TD-011).");
            AddPriority(ZoneEntryAck.MessageTypeId, nameof(ZoneEntryAck), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Client's acknowledgement that the zone snapshot dual gate opened (CR-ZI-8 step 11); a lost ack lets the stall timer reclaim the slot (CR-ZI-17). Provisional id (TD-011).");
            AddPriority(PlayerLeftZone.MessageTypeId, nameof(PlayerLeftZone), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "One-time social signal that a player left the zone (CR-ZI-17 point 2); audience is the zone's other connected clients. Provisional id (TD-011).");
            // Gateway Story 012 (quick spec session-handshake-schema-2026-11-11): the client's zone entry handshake, connection-level (ADR-014).
            AddPriority(SessionHandshake.MessageTypeId, nameof(SessionHandshake), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Zone entry handshake (CR-ZI-8 steps 2-3): characterId, targetZoneId, 16-byte token; never an AccountID (ADR-016 Decision 4). " +
                "A lost handshake leaves the client waiting at the zone gate. Connection-level: not session-ready gated, never held.");
            // TD-103 (quick spec client-logout-2026-12-11): the client's explicit disconnect, connection-level (ADR-014).
            AddPriority(LogoutRequest.MessageTypeId, nameof(LogoutRequest), DesignPillar.Infrastructure,
                MessageDirection.ClientToServer, "Explicit disconnect (ST-NET-1, AC-NC-26): clean-logout save, then PlayerLeftZone(Graceful) and no ghost TTL. " +
                "A lost request leaves the character as a ghost for SESSION_TTL_SECONDS. Connection-level: not session-ready gated, never held; no reply.");
            AddPriority(ZoneStateSnapshotFragment.MessageTypeId, nameof(ZoneStateSnapshotFragment), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Bulk snapshot fragment (bulk range 0xF000-0xFFFF); the snapshot must arrive complete and ordered. Cap-exempt via isCapExempt at enqueue; " +
                "transport fragmentation of the reliable send is the sender's concern. Provisional id (TD-011).");
            AddPriority(LocalPlayerIdentity.MessageTypeId, nameof(LocalPlayerIdentity), DesignPillar.Infrastructure,
                MessageDirection.ServerToOwningClient, "Client identity for request envelopes and self asserts (CR-ZI-8 between steps 5 and 6); must precede the snapshot on the same ordered channel; enqueued cap-exempt with the snapshot (CR-NET-7.7 connection-phase transfer).");

            // Entity Display Story 001: mob lifecycle notices, R-OD priority path (not cap-exempt).
            // 0xE1B0-0xE1BF reserved for mob lifecycle messages (quick spec mob-lifecycle-messages-2026-12-10 R7).
            AddPriority(MobEnteredZone.MessageTypeId, nameof(MobEnteredZone), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "Zone-wide notice of a mob spawned after the zone is Active (quick spec R1); a lost notice leaves the mob invisible to clients until they re-enter.");
            AddPriority(MobLeftZone.MessageTypeId, nameof(MobLeftZone), DesignPillar.SocialSignals,
                MessageDirection.ServerToAllZoneClients, "Zone-wide notice of a mob removed from the zone (quick spec R3); a lost notice leaves a corpse on clients.");

            return map;
        }

        /// <summary>
        /// MCR-3's multi-pillar resolution rule as a pure function: the highest-guarantee channel
        /// among <paramref name="taggedPillarChannels"/> wins, unless <paramref name="isDocumentedException"/>
        /// is <see langword="true"/>, in which case <paramref name="documentedExceptionChannel"/> is
        /// returned verbatim (the three named MCR-3 exceptions — <c>GoldSyncEvent</c>,
        /// <c>LootBidUpdate</c>, <c>PartyMemberHealthUpdate</c> — stay on their self-correcting
        /// channel rather than escalating).
        /// </summary>
        /// <param name="taggedPillarChannels">
        /// The delivery-guarantee channel each pillar tag independently requires for this specific
        /// message (per MCR-1's per-pillar guarantee table). Must contain at least one element.
        /// </param>
        /// <param name="isDocumentedException">
        /// <see langword="true"/> if this message is a documented MCR-3 exception row (see
        /// <see cref="MessageRoutingEntry.IsMcr3Exception"/>).
        /// </param>
        /// <param name="documentedExceptionChannel">
        /// Required when <paramref name="isDocumentedException"/> is <see langword="true"/> — the
        /// explicitly documented override channel (e.g. <see cref="NetworkChannel.ReliableUnordered"/>
        /// for <c>GoldSyncEvent</c>).
        /// </param>
        /// <example>
        /// <code>
        /// // KillEvent-shape: Pillar 1 (R-OD) + Pillar 3 (R-OD), no exception -&gt; R-OD.
        /// NetworkChannel killEvent = MessageRoutingRegistry.ResolveMultiPillarChannel(
        ///     new[] { NetworkChannel.ReliableOrdered, NetworkChannel.ReliableOrdered }, isDocumentedException: false);
        ///
        /// // GoldSyncEvent: Pillar 1, documented exception -&gt; stays R-U.
        /// NetworkChannel goldSync = MessageRoutingRegistry.ResolveMultiPillarChannel(
        ///     new[] { NetworkChannel.ReliableUnordered }, isDocumentedException: true, NetworkChannel.ReliableUnordered);
        /// </code>
        /// </example>
        public static NetworkChannel ResolveMultiPillarChannel(
            IReadOnlyList<NetworkChannel> taggedPillarChannels,
            bool isDocumentedException,
            NetworkChannel? documentedExceptionChannel = null)
        {
            if (taggedPillarChannels == null)
            {
                throw new ArgumentNullException(nameof(taggedPillarChannels));
            }

            if (taggedPillarChannels.Count == 0)
            {
                throw new ArgumentException("At least one tagged pillar channel must be supplied.", nameof(taggedPillarChannels));
            }

            if (isDocumentedException)
            {
                if (!documentedExceptionChannel.HasValue)
                {
                    throw new ArgumentException(
                        "documentedExceptionChannel must be supplied when isDocumentedException is true.",
                        nameof(documentedExceptionChannel));
                }

                return documentedExceptionChannel.Value;
            }

            NetworkChannel max = taggedPillarChannels[0];
            for (int i = 1; i < taggedPillarChannels.Count; i++)
            {
                if (taggedPillarChannels[i] > max)
                {
                    max = taggedPillarChannels[i];
                }
            }

            return max;
        }

        /// <summary>
        /// EC-MCR-1 / AC-MCR-03: validates that <paramref name="messageTypeId"/> has a registry row
        /// before "registering a handler" for it. A registered ID returns its classified
        /// <see cref="MessageRoutingResult"/> unconditionally (no debug/release distinction applies
        /// to already-classified messages). An unregistered ID behaves per <paramref name="isDevelopmentBuild"/>:
        /// in a debug build, raises <see cref="PendingSchemaDispatchException"/>; in a release build,
        /// returns an R-U fallback result and (test/dev-build-only) notifies <paramref name="observer"/>'s
        /// <c>OnUnclassifiedMessageTypeLogged</c> callback. No crash occurs in either configuration —
        /// this method either returns normally or throws a specific, documented exception; it never
        /// lets an unregistered ID silently disappear.
        /// </summary>
        /// <param name="messageTypeId">The <c>MessageTypeID</c> being registered/dispatched.</param>
        /// <param name="isDevelopmentBuild">
        /// Whether the running build is a debug build (see <see cref="BuildConfiguration.IsDevelopmentBuild"/>
        /// remarks for why this is an explicit parameter rather than an internal <c>#if</c> branch).
        /// </param>
        /// <example>
        /// <code>
        /// MessageRoutingResult result = MessageRoutingRegistry.ValidateAndRoute(
        ///     messageTypeId: 0x9999, isDevelopmentBuild: BuildConfiguration.IsDevelopmentBuild);
        /// if (!result.WasClassified)
        /// {
        ///     // release build: routed to result.RoutedChannel (R-U), anomaly already logged.
        /// }
        /// </code>
        /// </example>
        public static MessageRoutingResult ValidateAndRoute(
            ushort messageTypeId,
            bool isDevelopmentBuild
#if UNITY_INCLUDE_TESTS || DEVELOPMENT_BUILD
            , INetworkTestObserver observer = null
#endif
            )
        {
            if (TryGetEntry(messageTypeId, out MessageRoutingEntry entry))
            {
                return MessageRoutingResult.Classified(entry);
            }

            if (isDevelopmentBuild)
            {
                throw new PendingSchemaDispatchException(messageTypeId);
            }

#if UNITY_INCLUDE_TESTS || DEVELOPMENT_BUILD
            observer?.OnUnclassifiedMessageTypeLogged(messageTypeId);
#endif

            return MessageRoutingResult.UnclassifiedFallback(messageTypeId);
        }
    }
}
