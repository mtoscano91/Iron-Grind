namespace IronGrind.Tests.EditMode.Architecture
{
    /// <summary>
    /// Data for <see cref="AssemblyBoundary_Tests"/> (ADR-012 Decision 6, check 1). Every top-level type
    /// defined in <c>IronGrind.Foundation</c> must be on <see cref="SharedAllowList"/>, as a full
    /// reflection name (<c>Namespace.TypeName</c>; generic types carry their arity suffix, for example
    /// <c>`1</c>). Nested and compiler-generated types are matched through their declaring type.
    /// The not-yet-moved list was removed when the last system moved (Character Stats Story 010,
    /// 2026-10-08). A type is added to <c>Foundation</c> by adding an entry with its client consumer named;
    /// move stories used to edit this file, and new shared types still do.
    /// </summary>
    internal static class AssemblyBoundaryLists
    {
        /// <summary>
        /// Types that belong in <c>IronGrind.Foundation</c> by ADR-012 Decision 3 rule 3 or Decision 7.
        /// An entry is added only with its client consumer named in a comment beside it.
        /// </summary>
        internal static readonly string[] SharedAllowList =
        {
            // Ids used by client screens and wire messages. "planned" marks a consumer that is not built
            // yet: the type is shared by ADR-012 Decision 6 because it appears in wire messages.
            "IronGrind.CharacterStats.EntityID",   // consumer: LevelingHudController, RespecScreenPresenter, LevelUpOverlayPresenter
            "IronGrind.CharacterStats.ItemID",     // consumer (planned): inventory and item tooltip screens
            "IronGrind.CharacterStats.StatID",     // consumer: RespecScreenPresenter, PlayerResourceClusterPresenter
            "IronGrind.Currency.CharacterID",      // consumer (planned): client session and gold display (wire id)
            "IronGrind.CharacterPersistence.ZoneID",    // consumer (planned): client session and zone transition messages (wire id)
            "IronGrind.Currency.GoldTransactionReason", // consumer (planned): gold sync event display (wire enum)
            "IronGrind.Networking.NgoSharedSettings",   // consumer: ZoneEntryDevHarness client NetworkConfig (must equal the zone's; Story 017)

            // Authentication HTTPS bodies and their codec (src/Foundation/Shared/Auth/, ADR-016 Decision 2 and 6;
            // Authentication Story 002). Consumer of every entry below (planned): client auth client, Story 015.
            "IronGrind.Authentication.AuthBodyCodec",       // consumer (planned): client auth client (Story 015)
            "IronGrind.Authentication.AuthFailureReason",   // consumer (planned): login screen error display (Story 015)
            "IronGrind.Authentication.ConnectionRequest",   // consumer (planned): client auth client (Story 015)
            "IronGrind.Authentication.LoginResponse",       // consumer (planned): client auth client (Story 015)
            "IronGrind.Authentication.RegistrationError",   // consumer (planned): registration screen error display (Story 015)
            "IronGrind.Authentication.RegistrationRequest", // consumer (planned): client auth client (Story 015)
            "IronGrind.Authentication.RegistrationResult",  // consumer (planned): client auth client (Story 015)

            // Item Database: static definition data both sides load (whole folder is shared, ADR-012
            // Decision 6). The consumer of every entry below is planned, not built.
            "IronGrind.ItemDatabase.ConsumableData",        // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.EffectType",            // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ElementType",           // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.EquipmentData",         // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.GearSlot",              // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.GearTier",              // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.IItemDatabase",         // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ItemCategory",          // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ItemDatabase",          // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ItemDatabaseSeeder",    // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ItemDefinition",        // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ValidationSeverity",    // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ValidationIssue",       // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ValidationResult",      // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ItemDefinitionValidator", // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.MvpItemRecordData",     // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.ScrollData",            // consumer: item tooltip and inventory screens
            "IronGrind.ItemDatabase.StatModifierEntry",     // consumer: item tooltip and inventory screens

            // Inventory: enums that networking-wire-protocol.md defines as wire enums.
            "IronGrind.InventorySystem.DiscardFailReason", // consumer (planned): inventory screen (wire enum, DiscardResult message)
            "IronGrind.InventorySystem.MoveFailReason",    // consumer (planned): inventory screen (wire enum, MoveResult message)
            "IronGrind.InventorySystem.InventoryConstants", // consumer (planned): inventory screen and the InventoryFullSync / InventorySlotUpdate codecs (slot count; Inventory Story 012)

            // Party System: the member status is a wire enum decoded by the client party panel.
            "IronGrind.PartySystem.PartyMemberStatus", // consumer (planned): client party panel via PartyStateUpdate decode (Party Story 006 wire codec)

            // Enhancement: the result code is a wire enum decoded by clients (Enhancement Story 010).
            "IronGrind.EnhancementSystem.EnhancementResultCode", // consumer (planned): Enhancement UI epic (wire enum, EnhancementAttemptResult and EnhancementPreviewRejected messages)

            // Class definitions shown by the respec flow.
            "IronGrind.LevelingSystem.ClassDefinition", // consumer: RespecScreenPresenter
            "IronGrind.LevelingSystem.IClassRegistry",  // consumer: RespecScreenPresenter
            "IronGrind.LevelingSystem.ClassRegistry",   // consumer: RespecScreenPresenter
            "IronGrind.LevelingSystem.ClassDatabase",      // consumer (planned): client fills its ClassRegistry for the respec screen (Skill System Story 013)
            "IronGrind.LevelingSystem.ClassDefinitionEntry", // consumer (planned): same, savable ClassDatabase entry

            // Skill System: wire types (Skill System Story 001). The consumer of every entry below is planned.
            "IronGrind.SkillSystem.SkillID",                // consumer (planned): Combat UI skill bar (SkillCastRequest / SkillCastResult wire id)
            "IronGrind.SkillSystem.ClassType",              // consumer (planned): character creation and skill bar (wire enum)
            "IronGrind.SkillSystem.TargetConstraint",       // consumer (planned): Combat UI target validation hints (wire enum)
            "IronGrind.SkillSystem.SkillEffectType",        // consumer (planned): Combat UI skill feedback (wire enum)
            "IronGrind.SkillSystem.SkillCastRejectionCode", // consumer (planned): Combat UI cast rejection feedback (SkillCastResult.rejectionCode)
            "IronGrind.SkillSystem.ISkillCatalog",          // consumer: ClientSkillCatalog (read seam over SkillDatabase; Client State Mirror Story 005)
            "IronGrind.SkillSystem.SkillCatalogEntry",      // consumer: ClientSkillCatalog, ClientActionSlotPresentationSource (Client State Mirror Story 005)

            // Leveling: client read model (ADR-012 Decision 7).
            "IronGrind.LevelingSystem.LevelingDisplayFormulas", // consumer: LevelUpOverlayPresenter, RespecScreenPresenter
            "IronGrind.LevelingSystem.ILocalPlayerLevelingView", // consumer: RespecScreenPresenter
            "IronGrind.LevelingSystem.IRespecRequestSender",     // consumer: RespecScreenPresenter
            "IronGrind.LevelingSystem.ILevelingEventBroadcaster", // consumer: LevelUpOverlayPresenter
            "IronGrind.LevelingSystem.LevelUpEventArgs",          // consumer: LevelUpOverlayPresenter
            "IronGrind.LevelingSystem.XpThresholdTable",          // consumer: PlayerResourceClusterPresenter (XP bar; receives Values as a list — wiring by the client composition root is planned)

            // Character Stats: client read model (ADR-012 Decision 7).
            "IronGrind.CharacterStats.ILocalPlayerStatsView",         // consumer: PlayerResourceClusterPresenter, RespecScreenPresenter
            "IronGrind.CharacterStats.LocalPlayerStatChangedHandler", // consumer: PlayerResourceClusterPresenter

            // Networking (ADR-012 Decision 4): message schemas, the codecs that read and write them, wire enums,
            // and logic both sides or the client run. "planned" marks a consumer that is not built yet.
            // Networking: wire message schemas
            "IronGrind.Networking.ServerMessageEnvelope",       // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.ClientEntityMessageEnvelope", // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.DamageEvent",                 // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.SelfDamageEvent",             // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.GoldSyncEvent",               // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.GoldSyncEventForcedDelivery", // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.CycleTimerBroadcast",         // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.EntityPositionUpdate",        // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.EntityHealthUpdate",          // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.PartyMemberHealthUpdate",     // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.SelfResourceUpdate",          // consumer (planned): client resource mirror (Client State Mirror Story 006; wire schema)
            "IronGrind.Networking.SelfPositionUpdate",          // consumer (planned): client entity registry (Entity Display Story 005; wire schema)
            "IronGrind.Networking.LocalPlayerIdentity",          // consumer (planned): client session, request senders (wire schema; Client State Mirror Story 014)
            "IronGrind.Networking.LocalPlayerIdentityCodec",     // consumer (planned): client session (codec; Client State Mirror Story 014)
            "IronGrind.Networking.HitCheckResult",              // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.AutoFaceEvent",               // consumer (planned): client message handlers (wire schema; Auto-Attack Combat Story 009)
            "IronGrind.Networking.SkillUnlockNotification",             // consumer (planned): client message handlers, HUD skill bar (wire schema; Skill System Story 003)
            "IronGrind.Networking.SkillUnlockNotificationCodec",        // consumer (planned): client message handlers (codec; Skill System Story 003)
            "IronGrind.Networking.SkillCastRequest",                    // consumer (planned): client skill bar cast sender (wire schema; Skill System Story 004)
            "IronGrind.Networking.SkillCastRequestCodec",               // consumer (planned): client skill bar cast sender (codec; Skill System Story 004)
            "IronGrind.Networking.SkillCastResult",                     // consumer (planned): client message handlers, Combat UI (wire schema; Skill System Story 009)
            "IronGrind.Networking.SkillCastResultCodec",                // consumer (planned): client message handlers (codec; Skill System Story 009)
            "IronGrind.Networking.SkillCooldownUpdate",                 // consumer (planned): HUD skill bar cooldown sweep (wire schema; Skill System Story 009)
            "IronGrind.Networking.SkillCooldownUpdateCodec",            // consumer (planned): client message handlers (codec; Skill System Story 009)
            "IronGrind.Networking.SkillCooldownSnapshot",               // consumer (planned): HUD skill bar cooldown restore on join (wire schema; Skill System Story 010)
            "IronGrind.Networking.SkillCooldownSnapshotCodec",          // consumer (planned): client message handlers (codec; Skill System Story 010)
            "IronGrind.Networking.SkillCooldownEntry",                  // consumer (planned): client message handlers (snapshot entry; Skill System Story 010)
            "IronGrind.Networking.HeartbeatMessage",            // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.SetTarget",                   // consumer (planned): client message handlers (wire schema)
            "IronGrind.Networking.SetAutoAttack",               // consumer (planned): Combat UI auto-attack toggle sender (wire schema; Auto-Attack Combat Story 006)
            "IronGrind.Networking.MovementIntentMessage",       // consumer (planned): client MovementIntentProducer (Movement Story 012) / server intake (Story 004) (wire schema)
            "IronGrind.Networking.EnhancementAttemptRequest",       // consumer (planned): Enhancement UI epic, confirm-enhancement request sender (wire schema)
            "IronGrind.Networking.EnhancementRequestReceived",      // consumer (planned): Enhancement UI epic, acknowledgment handler (wire schema)
            "IronGrind.Networking.EnhancementAttemptResultMessage", // consumer (planned): Enhancement UI epic, result handler (wire schema; wire name EnhancementAttemptResult)
            "IronGrind.Networking.CancelEnhancement",               // consumer (planned): Enhancement UI epic, selection cancel sender (wire schema)
            "IronGrind.Networking.EnhancementPreviewRequest",       // consumer (planned): Enhancement UI epic, preview request sender (wire schema)
            "IronGrind.Networking.EnhancementStateUpdate",          // consumer (planned): Enhancement UI epic, probability display (wire schema)
            "IronGrind.Networking.EnhancementPreviewRejected",      // consumer (planned): Enhancement UI epic, selection-cleared message (wire schema)
            "IronGrind.Networking.ServerBroadcast_Enhancement9",    // consumer (planned): Enhancement UI epic, +9 announcement display (wire schema)
            "IronGrind.Networking.OpenNPCInteraction",              // consumer (planned): NPC shop and enhancement screens, session open sender (wire schema)
            "IronGrind.Networking.CloseNPCInteraction",             // consumer (planned): NPC shop and enhancement screens, session close sender (wire schema)
            "IronGrind.Networking.NPCInteractionOpened",            // consumer (planned): NPC shop and enhancement screens, session handler (wire schema)
            "IronGrind.Networking.RejectedNotInTownHub",            // consumer (planned): NPC shop screen, rejection handler (wire schema)
            "IronGrind.Networking.InventorySlotEntry",              // consumer (planned): Inventory UI epic, client bag model (wire schema; entry of both inventory sync messages)
            "IronGrind.Networking.InventorySlotUpdate",             // consumer (planned): Inventory UI epic, client bag model (wire schema)
            "IronGrind.Networking.InventoryFullSync",               // consumer (planned): Inventory UI epic, client bag model (wire schema)
            "IronGrind.Networking.ZoneFullResponse",                // consumer (planned): client zone entry flow, join rejection handler (wire schema; Zone Instancing Story 006)
            "IronGrind.Networking.ZoneSnapshotRequest",             // consumer (planned): client zone entry flow, snapshot retransmit sender (wire schema)
            "IronGrind.Networking.ZoneSessionEnded",                // consumer (planned): client session handler, zone teardown (wire schema)
            "IronGrind.Networking.PlayerJoinedZone",                // consumer (planned): client entity spawner, player appeared (wire schema)
            "IronGrind.Networking.PlayerLeftZone",                  // consumer (planned): client entity spawner, player left (wire schema; Zone Instancing Story 011)
            "IronGrind.Networking.ZoneEntryAck",                    // consumer (planned): client zone entry flow, dual-gate ack (wire schema; Zone Instancing Story 011)
            "IronGrind.Networking.SessionHandshake",                // consumer (planned): client zone entry flow, handshake sender (wire schema; Gateway Story 012, sent in Authentication Story 017)
            "IronGrind.Networking.LogoutRequest",                   // consumer: ClientZoneSession.Leave sends it (TD-103, quick spec client-logout-2026-12-11)
            "IronGrind.Networking.EntityState",                     // consumer (planned): client zone snapshot reader, entity spawn state (wire schema; snapshot payload entry)
            "IronGrind.Networking.ZoneStateSnapshotFragment",       // consumer (planned): client zone snapshot reassembly (wire schema)
            "IronGrind.Networking.EquipRequest",                    // consumer (planned): Inventory UI equipment panel, equip/unequip sender (wire schema; Equipment Story 008)
            "IronGrind.Networking.EquipResultMessage",              // consumer (planned): Inventory UI equipment panel, result handler (wire schema; wire name EquipResult)
            "IronGrind.Networking.EquipFailReason",                 // consumer (planned): Inventory UI equipment panel (wire enum of EquipResult)
            "IronGrind.Networking.AppearanceChangedEvent",          // consumer (planned): character appearance renderer / VFX (wire schema; Equipment Story 009)
            "IronGrind.Networking.EntityDied",                      // consumer (planned): client death overlay / VFX (wire schema; Death & Respawn Story 005)
            "IronGrind.Networking.DeathStateEntered",               // consumer (planned): client death overlay / VFX (wire schema; Death & Respawn Story 005)
            "IronGrind.Networking.EntityRespawned",                 // consumer (planned): client death overlay / VFX (wire schema; Death & Respawn Story 005)
            "IronGrind.Networking.RespawnConfirmed",                // consumer (planned): client death overlay / VFX (wire schema; Death & Respawn Story 005)
            "IronGrind.Networking.MobEnteredZone",                  // consumer (planned): ClientEntityRegistry (wire schema; Entity Display Story 001/005)
            "IronGrind.Networking.MobLeftZone",                     // consumer (planned): ClientEntityRegistry (wire schema; Entity Display Story 001/005)
            "IronGrind.Networking.PartyMemberSlot",                 // consumer (planned): client party panel (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyStateUpdate",                // consumer (planned): client party panel (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyDisbanded",                  // consumer (planned): client party panel (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyInviteRequest",              // consumer (planned): client party UI sender (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyInviteReceived",             // consumer (planned): client invite banner (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyInviteResponse",             // consumer (planned): client invite banner (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyLeaveRequest",               // consumer (planned): client party UI sender (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyDisbandRequest",             // consumer (planned): client party UI sender (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyInviteResult",               // consumer (planned): client party UI feedback (wire schema; Party System Story 006)
            "IronGrind.Networking.PartyInviteResultCode",           // consumer (planned): client party UI feedback (wire enum; Party System Story 006)
            "IronGrind.Networking.PartyXpIneligibleNotice",         // consumer (planned): client party panel / chat notice (wire schema; Party System Story 006)
            "IronGrind.Networking.BuyRequest",                      // consumer (planned): NPC shop screen, buy sender (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.BuyResult",                       // consumer (planned): NPC shop screen, buy result handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.SellRequest",                     // consumer (planned): NPC shop screen, sell sender (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.SellResult",                      // consumer (planned): NPC shop screen, sell result handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedNoNPCSession",            // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedInvalidQuantity",         // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedItemNotInCatalog",        // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedInsufficientFunds",       // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedInventoryFull",           // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedRateLimited",             // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedInvalidSlot",             // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedItemMismatch",            // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedSlotLocked",              // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.RejectedUnsellable",              // consumer (planned): NPC shop screen, rejection handler (wire schema; NPC Shop Story 003)
            "IronGrind.Networking.UseItemRequest",                  // consumer (planned): consumable use sender, hotbar/bag (wire schema; Consumable Use Story 001)
            "IronGrind.Networking.UseItemResult",                   // consumer (planned): consumable use result handler (wire schema; Consumable Use Story 001)
            "IronGrind.Networking.UseItemRejected",                 // consumer (planned): consumable use rejection handler, releases predicted cooldown (wire schema; Consumable Use Story 001)
            "IronGrind.Networking.UseItemRejectedReason",           // consumer (planned): consumable use rejection handler (wire enum; Consumable Use Story 001)
            "IronGrind.Networking.PartyChatRequest",                // consumer (planned): party chat panel sender (wire schema; Party Chat Story 001)
            "IronGrind.Networking.PartyChatMessage",                // consumer (planned): party chat panel receiver, pending -> confirmed (wire schema; Party Chat Story 001)
            "IronGrind.Networking.PartyChatRejected",               // consumer (planned): party chat panel, pending -> failed (wire schema; Party Chat Story 001)
            "IronGrind.Networking.PartyChatRejectedReason",         // consumer (planned): party chat panel rejection strings (wire enum; Party Chat Story 001)
            "IronGrind.Networking.PartyChatThrottled",              // consumer (planned): party chat panel throttle toast (wire schema; Party Chat Story 001)
            "IronGrind.Networking.PartyChatWireConstants",          // consumer (planned): party chat input limits and counter (wire limits; Party Chat Story 001)
            "IronGrind.Networking.ActionSlotKind",                  // consumer (planned): action bar UI and layout save handler (wire enum; Combat UI Story 001)
            "IronGrind.Networking.ActionSlot",                      // consumer (planned): action bar UI and layout save handler (wire value type; Combat UI Story 001)
            "IronGrind.Networking.ActionBarLayout",                 // consumer (planned): action bar UI, layout save handler and record column (wire value type; Combat UI Story 001)
            "IronGrind.Networking.ActionBarStructuralCheck",        // consumer (planned): server layout save handler, blanks bad slots (structural result; Combat UI Story 003)
            "IronGrind.Networking.SetActionBarLayout",              // consumer (planned): action bar layout sender (wire schema; Combat UI Story 001)
            "IronGrind.Networking.ActionBarLayoutMessage",          // consumer (planned): action bar layout receiver / server push (wire schema; Combat UI Story 001)
            "IronGrind.CombatUI.ActionSlotVisualState",             // consumer (planned): action bar presenter (Combat UI Story 007) (slot state enum; Combat UI Story 004)
            "IronGrind.CombatUI.ActionSlotState",                   // consumer (planned): action bar presenter (Combat UI Story 007), tap pipeline (Story 006) (slot state struct; Combat UI Story 004)
            "IronGrind.CombatUI.CooldownFraction",                  // consumer (planned): action bar presenter (Combat UI Story 007) (F-CUI-1 and countdown seconds; Combat UI Story 004)
            "IronGrind.CombatUI.ActionSlotStateModel",              // consumer (planned): action bar presenter (Combat UI Story 007), tap pipeline (Story 006) (slot state derivation; Combat UI Story 004)
            "IronGrind.CombatUI.ILocalActionBarView",               // consumer (planned): action bar presenter (Combat UI Story 007) (view interface; Combat UI Story 004)
            "IronGrind.CombatUI.ILocalSkillStateView",              // consumer (planned): action bar presenter (Combat UI Story 007) (view interface; Combat UI Story 004)
            "IronGrind.CombatUI.ILocalPotionStateView",             // consumer (planned): action bar presenter (Combat UI Story 007) (view interface; Combat UI Story 004)
            "IronGrind.CombatUI.ILocalDeathStateView",              // consumer (planned): action bar presenter (Combat UI Story 007) (view interface; Combat UI Story 004)
            "IronGrind.CombatUI.ISkillCastRequestSender",           // consumer (planned): action bar tap pipeline (Combat UI Story 006) (sender interface; Combat UI Story 004)
            "IronGrind.CombatUI.IUseItemRequestSender",             // consumer (planned): action bar tap pipeline (Combat UI Story 006) (sender interface; Combat UI Story 004)
            "IronGrind.CombatUI.PotionClientCooldowns",             // consumer (planned): Client State Mirror message wiring, tap pipeline (Combat UI Story 006) (client potion timers + prediction; Combat UI Story 005)
            "IronGrind.CombatUI.PotionUseOutcome",                  // consumer (planned): action bar tap pipeline (Combat UI Story 006) (TryUse result; Combat UI Story 005)
            "IronGrind.CombatUI.ActionBarTapPipeline",              // consumer (planned): action bar presenter (Combat UI Story 007) (tap pre-checks, results, layout debounce; Combat UI Story 006)
            "IronGrind.CombatUI.ActionBarTapDecision",              // consumer (planned): action bar presenter (Combat UI Story 007) (tap / result outcome; Combat UI Story 006)
            "IronGrind.CombatUI.ActionBarTapDecisionKind",          // consumer (planned): action bar presenter (Combat UI Story 007) (decision kind; Combat UI Story 006)
            "IronGrind.CombatUI.ActionBarFeedback",                 // consumer (planned): action bar presenter (Combat UI Story 007) (feedback to render; Combat UI Story 006)
            "IronGrind.CombatUI.ILocalTargetView",                  // consumer (planned): Client State Mirror, tap pipeline (view interface; Combat UI Story 006)
            "IronGrind.CombatUI.ILocalPartyView",                   // consumer (planned): Client State Mirror, tap pipeline (view interface; Combat UI Story 006)
            "IronGrind.CombatUI.ILocalResourceView",                // consumer (planned): Client State Mirror, tap pipeline (view interface; Combat UI Story 006)
            "IronGrind.CombatUI.ISkillCooldownPrediction",          // consumer (planned): Client State Mirror implements it, tap pipeline (optimistic skill cooldown; Combat UI Story 006)
            "IronGrind.CombatUI.IActionBarLayoutSender",            // consumer (planned): action bar layout editing (Combat UI Story 007) (sender interface; Combat UI Story 004)
            "IronGrind.CombatUI.IClientTickClock",                  // consumer: SkillBarPresenter (skill arc tick); Client State Mirror implements it (Combat UI Story 007)
            "IronGrind.CombatUI.IReduceMotionSource",               // consumer: SkillBarPresenter (Reduce Motion); settings screen implements it later (Combat UI Story 007)
            "IronGrind.CombatUI.IActionSlotPresentationSource",     // consumer: SkillBarPresenter (icons, names, tier chip) (Combat UI Story 007)
            "IronGrind.CombatUI.LocalActionBarLayout",              // consumer: SkillBarPresenter (local layout copy the tap pipeline reads) (Combat UI Story 007)
            "IronGrind.CombatUI.ActionBarLayoutChangeSource",       // consumer: SkillBarPresenter (local vs server layout change) (Combat UI Story 007)
            "IronGrind.CombatUI.SlotPressRecognizer",               // consumer: SlotPressInput (tap recognition; Story 008 long-press) (Combat UI Story 007b)
            "IronGrind.CombatUI.ILocalChatLineSink",                // consumer: SkillBarPresenter (party cooldown line); chat panel implements it later (Combat UI Story 007b)
            "IronGrind.CombatUI.IMpBarFlashSink",                   // consumer: SkillBarPresenter (InsufficientMana); PlayerResourceController implements it (Combat UI Story 007b)
            "IronGrind.CombatUI.SlotPressOutcome",                  // consumer: SlotPressInput (tap vs long-press on release) (Combat UI Story 008)
            "IronGrind.CombatUI.IBindingMenuCatalog",               // consumer: SkillBarPresenter, BindingMenuModel (class skills, potion items); Client State Mirror implements it later (Combat UI Story 008)
            "IronGrind.CombatUI.ILocalAutoAttackView",              // consumer: SkillBarPresenter (combat / prohibited / beat); Client State Mirror implements it later (Combat UI Story 009)
            "IronGrind.CombatUI.IAutoAttackRequestSender",          // consumer: SkillBarPresenter via AutoAttackToggleModel (SetAutoAttack sender interface; Combat UI Story 009)
            "IronGrind.CombatUI.ITargetRequestSender",              // consumer: ClientTargetRequestSender (SetTarget sender interface; Client State Mirror Story 004)
            "IronGrind.CombatUI.AutoAttackToggleModel",             // consumer: SkillBarPresenter (client-owned ON / OFF flag, tap rule) (Combat UI Story 009)
            "IronGrind.CombatUI.AutoAttackTapOutcome",              // consumer: SkillBarPresenter, AutoAttackTapped event (Combat UI Story 009)
            "IronGrind.CombatUI.AutoAttackToggleVisual",            // consumer: AutoAttackToggleView, AutoAttackToggleAnimator (Combat UI Story 009)
            // Networking: codecs
            "IronGrind.Networking.MessageEnvelopeCodec",        // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.BatchHeaderCodec",            // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.BatchSubMessageCodec",        // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.BatchSubMessageFraming",      // consumer: ClientMessageDispatcher (Client State Mirror Story 001)
            "IronGrind.Networking.BatchMessageTypeIds",         // consumer: ClientMessageDispatcher (Client State Mirror Story 001)
            "IronGrind.Networking.GoldSyncForcedDeliveryCodec", // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.SelfDamageEventCodec",        // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.SetTargetCodec",              // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.SetAutoAttackCodec",          // consumer (planned): Combat UI auto-attack toggle sender (codec; Auto-Attack Combat Story 006)
            "IronGrind.Networking.ActionBarLayoutBodyCodec",    // consumer (planned): layout save handler and record column (shared 41-byte body codec; Combat UI Story 001)
            "IronGrind.Networking.SetActionBarLayoutCodec",     // consumer (planned): action bar layout sender / server dispatcher (codec; Combat UI Story 001)
            "IronGrind.Networking.ActionBarLayoutMessageCodec", // consumer (planned): action bar layout receiver / server push (codec; Combat UI Story 001)
            "IronGrind.Networking.MovementIntentMessageCodec",  // consumer (planned): client MovementIntentProducer (Movement Story 012) / server intake (Story 004) (codec)
            "IronGrind.Networking.EnhancementAttemptRequestCodec",       // consumer (planned): Enhancement UI epic, request writer (codec)
            "IronGrind.Networking.EnhancementRequestReceivedCodec",      // consumer (planned): Enhancement UI epic, acknowledgment reader (codec)
            "IronGrind.Networking.EnhancementAttemptResultMessageCodec", // consumer (planned): Enhancement UI epic, result reader (codec)
            "IronGrind.Networking.CancelEnhancementCodec",               // consumer (planned): Enhancement UI epic, cancel writer (codec)
            "IronGrind.Networking.EnhancementPreviewRequestCodec",       // consumer (planned): Enhancement UI epic, preview request writer (codec)
            "IronGrind.Networking.EnhancementStateUpdateCodec",          // consumer (planned): Enhancement UI epic, probability reader (codec)
            "IronGrind.Networking.EnhancementPreviewRejectedCodec",      // consumer (planned): Enhancement UI epic, preview rejection reader (codec)
            "IronGrind.Networking.ServerBroadcast_Enhancement9Codec",    // consumer (planned): Enhancement UI epic, +9 announcement reader (codec)
            "IronGrind.Networking.OpenNPCInteractionCodec",              // consumer (planned): NPC shop and enhancement screens, session open writer (codec)
            "IronGrind.Networking.CloseNPCInteractionCodec",             // consumer (planned): NPC shop and enhancement screens, session close writer (codec)
            "IronGrind.Networking.NPCInteractionOpenedCodec",            // consumer (planned): NPC shop and enhancement screens, session reader (codec)
            "IronGrind.Networking.RejectedNotInTownHubCodec",            // consumer (planned): NPC shop screen, rejection reader (codec)
            "IronGrind.Networking.InventorySlotUpdateCodec",             // consumer (planned): Inventory UI epic, bag change reader (codec)
            "IronGrind.Networking.InventoryFullSyncCodec",               // consumer (planned): Inventory UI epic, bag replacement reader (codec)
            "IronGrind.Networking.ZoneFullResponseCodec",                // consumer (planned): client zone entry flow, join rejection reader (codec)
            "IronGrind.Networking.ZoneSnapshotRequestCodec",             // consumer (planned): client zone entry flow, retransmit request writer (codec)
            "IronGrind.Networking.ZoneSessionEndedCodec",                // consumer (planned): client session handler, teardown reader (codec)
            "IronGrind.Networking.PlayerJoinedZoneCodec",                // consumer (planned): client entity spawner, player appeared reader (codec)
            "IronGrind.Networking.PlayerLeftZoneCodec",                  // consumer (planned): client entity spawner, player left reader (codec)
            "IronGrind.Networking.ZoneEntryAckCodec",                    // consumer (planned): client zone entry flow, ack writer (codec)
            "IronGrind.Networking.SessionHandshakeCodec",                // consumer (planned): client zone entry flow, handshake writer (codec; Authentication Story 017)
            "IronGrind.Networking.EntityStateCodec",                     // consumer (planned): client zone snapshot reader, entry reader (codec)
            "IronGrind.Networking.ZoneStateSnapshotFragmentCodec",       // consumer (planned): client zone snapshot reassembly, fragment reader (codec)
            "IronGrind.Networking.EquipRequestCodec",                    // consumer (planned): Inventory UI equipment panel, request writer (codec)
            "IronGrind.Networking.EquipResultMessageCodec",              // consumer (planned): Inventory UI equipment panel, result reader (codec)
            "IronGrind.Networking.AppearanceChangedEventCodec",          // consumer (planned): character appearance renderer / VFX (codec; Equipment Story 009)
            "IronGrind.Networking.EntityDiedCodec",                      // consumer (planned): client death overlay / VFX (codec; Death & Respawn Story 005)
            "IronGrind.Networking.DeathStateEnteredCodec",               // consumer (planned): client death overlay / VFX (codec; Death & Respawn Story 005)
            "IronGrind.Networking.EntityRespawnedCodec",                 // consumer (planned): client death overlay / VFX (codec; Death & Respawn Story 005)
            "IronGrind.Networking.RespawnConfirmedCodec",                // consumer (planned): client death overlay / VFX (codec; Death & Respawn Story 005)
            "IronGrind.Networking.MobEnteredZoneCodec",                  // consumer (planned): ClientEntityRegistry (codec; Entity Display Story 001/005)
            "IronGrind.Networking.MobLeftZoneCodec",                     // consumer (planned): ClientEntityRegistry (codec; Entity Display Story 001/005)
            "IronGrind.Networking.WireStringCodec",                      // consumer (planned): client message read path, length-prefixed UTF-8 names (codec helper)
            "IronGrind.Networking.WireEnumCodec",               // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.WireFixedPointCodec",         // consumer (planned): client message read and write path (codec)
            "IronGrind.Networking.WireIdCodec",                 // consumer (planned): client message read and write path (codec)
            // Networking: wire enums
            "IronGrind.Networking.DamageType",             // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.DisconnectReason",       // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.DisconnectType",         // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.EntityType",             // consumer (planned): client zone snapshot reader (wire enum)
            "IronGrind.Networking.HitResult",              // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.JoinRejectedReason",     // consumer (planned): client zone entry flow, rejection message (wire enum)
            "IronGrind.Networking.MessageDirection",       // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.MessageDeliveryContext", // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.NetworkChannel",         // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.DesignPillar",           // consumer (planned): client message handlers (wire enum)
            "IronGrind.Networking.RUBatchCategory",        // consumer (planned): client message handlers (wire enum)
            // Networking: routing table
            "IronGrind.Networking.MessageRoutingRegistry",         // consumer (planned): client send and receive path (every call site consults the registry)
            "IronGrind.Networking.MessageRoutingEntry",            // consumer (planned): client send and receive path (every call site consults the registry)
            "IronGrind.Networking.MessageRoutingResult",           // consumer (planned): client send and receive path (every call site consults the registry)
            "IronGrind.Networking.PendingSchemaDispatchException", // consumer (planned): client send and receive path (every call site consults the registry)
            "IronGrind.Networking.BuildConfiguration",             // consumer (planned): client send and receive path (every call site consults the registry)
            // Movement System: one tuning asset for the zone server and the client (Movement Story 001)
            "IronGrind.MovementSystem.MovementTuning",       // consumer (planned): client touch input (joystick radius, dead zone, camera sensitivity — Movement Stories 010-011)
            "IronGrind.MovementSystem.MovementTuningValues", // consumer (planned): client touch input (Movement Stories 010-012)
            // Networking: rules both sides apply
            "IronGrind.Networking.ConnectionSequenceCounter", // consumer (planned): client send path (per-connection sequence numbers)
            "IronGrind.Networking.StaleDiscardComparer",      // consumer (planned): client receive path (stale-message discard)
            // Networking: logic the client runs
            "IronGrind.Networking.CycleTimerInterpolator",        // consumer (planned): client cycle-timer display (its doc comment: client-render-oriented interpolation)
            "IronGrind.Networking.HeartbeatActivityTracker",      // consumer (planned): client heartbeat sender (networking-wire-protocol.md CR-NET-7.10: heartbeats are client to server)
            "IronGrind.Networking.SelfDamageRecipientGuard",      // consumer (planned): client self-damage handling (its doc comment: client-side recipient check)
            "IronGrind.Networking.SelfDamageSuppressionGate",     // consumer (planned): client damage-number display (its doc comment: client-side suppression)
            "IronGrind.Networking.ZoneSnapshotReassemblyTracker", // consumer (planned): client zone-snapshot reassembly (networking-session.md: the client reassembles and gives up after the retransmit limit)
            // Networking: test observer
            "IronGrind.Networking.INetworkTestObserver",   // consumer: shared codecs take the observer as an optional parameter (tests and development builds only)
            "IronGrind.Networking.PersistenceWriteReason", // consumer: INetworkTestObserver signatures
            "IronGrind.Networking.SessionState",           // consumer: INetworkTestObserver signatures
            "IronGrind.Networking.ZoneState",              // consumer: INetworkTestObserver signatures
        };

        /// <summary>
        /// Namespaces whose every type is server-only, nested namespaces included: none may be defined in <c>IronGrind.Foundation</c>
        /// or <c>IronGrind.Client</c>, and each must have at least one type in <c>IronGrind.ServerLogic</c>.
        /// A move story adds its namespace here only if the whole namespace moved. Namespaces that keep
        /// shared types in <c>Foundation</c> (Networking, Currency, Character Stats, Leveling,
        /// Inventory) are not listed.
        /// </summary>
        internal static readonly string[] ServerOnlyNamespaces =
        {
            "IronGrind.DamageCalculation", // Damage Calculation Story 006
            "IronGrind.HitDetection",      // Hit Detection Story 001
            "IronGrind.LootTableSystem",   // Loot Table Story 014
            "IronGrind.NpcInteraction",    // Enhancement Story 013
            "IronGrind.Randomness",        // Damage Calculation Story 003 (ADR-013)
            "IronGrind.StatusEffects",     // Status Effects Story 001
        };
    }
}
