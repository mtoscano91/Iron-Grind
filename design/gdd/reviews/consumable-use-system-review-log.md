# Review Log — Consumable Use System

## Review — 2026-06-09 — Verdict: MAJOR REVISION NEEDED → Revised

Scope signal: L
Specialists: game-designer, economy-designer, network-programmer, systems-designer, qa-lead, ux-designer, creative-director (synthesis)
Blocking items: 21 | Recommended: 10
Summary: All three design pillars had unresolved blockers. Two root-cause upstream contract gaps were identified (ADR-001 dedup key missing message-type discriminator; no Resource Display Authority reconciliation contract) — these are documented as BLOCKING pre-implementation OQs (OQ-CUS-3, OQ-CUS-4) and must be authored before the implementation sprint. In-document: 18 blockers resolved including Player Fantasy rewrite (timing fantasy → resource judgment), EC-13 now client-blocked at full HP, F-CUS-3 rewritten with situational tier model (removed false "no dominant tier" claim), fifth hotbar state added, save schema corrected (SlotEffectType not persisted), atomicity guarantee added to Rule 3, MaxMP=0 guard added (new UseItemRejectedReason), AC suite expanded from 23 to 31 ACs including HotbarStateChangedEvent coverage and rewritten AC-CUS-19 (auto-attack cadence testability). OQ-CUS-1 reclassified from advisory to BLOCKING.
Prior verdict resolved: No — first review
Lean re-review status: Pending — run `/design-review design/gdd/consumable-use-system.md --depth lean` in a fresh session after OQ-CUS-3 and OQ-CUS-4 upstream contracts are authored.

## Review — 2026-06-11 — Verdict: APPROVED (lean re-review #3)
Scope signal: L
Specialists: Lean — single-session analysis
Blocking items: 3 (all resolved this session) | Recommended: 4
Summary: All prior structural blockers confirmed resolved. Three minor cleanup blockers found and fixed in session: (1) stale OQ-CUS-3 "required before implementation" tag in Rule 3 Step 3 replaced with resolution reference; (2) entities.yaml UseItemRequest note still flagged OQ-CUS-1 as BLOCKING — updated to RESOLVED; (3) no AC existed for the EC-12 requestId counter seeding contract introduced by OQ-CUS-1 resolution — AC-CUS-32 (Integration) added. Four recommended revisions noted: dedup key CharacterID/SenderEntityID naming inconsistency across ADR-001 and wire protocol (advisory), AC-CUS-12 hardcoded cooldown value (advisory), long-press threshold lacking AC (advisory), 6 bidirectionality rows still unverified (pre-sprint gate). No design decisions required. GDD is structurally sound and pillar-aligned; ready for implementation sprint after bidirectionality propagation check.
Prior verdict resolved: Yes — 2026-06-09 NEEDS REVISION (3 pre-implementation OQs) all resolved

## Review — 2026-06-09 — Verdict: NEEDS REVISION (lean re-review)
Scope signal: L
Specialists: Lean — single-session analysis
Blocking items: 1 (resolved this session) | Recommended: 2 (resolved this session)
Summary: All 18 in-document blockers from the prior full review confirmed resolved. One new in-document blocker found: HotbarStateChangedEvent `newState: HotbarSlotState` field referenced in ACs 28–31 but missing from the event schema in the Interactions table — fixed by adding the field and registering HotbarSlotState enum in entities.yaml. Two recommended revisions applied: party-system.md dependency notation updated (file is now Approved), 6 potion EffectMagnitude entries in entities.yaml updated from TBD to resolved values (F-CUS-3). Three pre-implementation BLOCKING OQs (CUS-1, CUS-3, CUS-4) remain open — upstream contracts not yet authored. GDD is structurally sound; path to approval requires authoring ADR-001 amendment (messageType discriminator), networking-session.md SessionHandshake amendment (lastSeenRequestId), and Resource Display Authority contract.
Prior verdict resolved: Partial — 18 prior in-doc blockers confirmed fixed; 3 pre-implementation OQs still open
Next: Author 3 upstream contracts, then run `/design-review design/gdd/consumable-use-system.md --depth lean` in a fresh session.

## Review — 2026-11-30 (lean re-review #4) — Verdict: NEEDS REVISION → fixed same session, accepted as Approved
Scope signal: L
Specialists: None (lean mode)
Blocking items: 3 | Recommended: 3 | Nice-to-Have: 1
Summary: Re-review after the Action Bar amendment (potions bind to the Combat UI action bar's 8 slots; no separate 2-slot hotbar). Core rules, server validation, per-type cooldowns and formulas were untouched; the gaps were propagation: Step 6b still showed generic toasts instead of the per-reason responses in action-bar.md; Rule 5 lacked the cooldown duration at use needed as the shared arc denominator by combat-ui.md F-CUI-1; the persistence rows and EC-10 still described two typed slots. All fixed (plus Overview / Player Fantasy wording, bag-total badge, gate table), with notes in character-persistence.md and the SkillBarLayout registry entry. User accepted as Approved without another re-review.
Prior verdict resolved: Yes — 2026-06-11 APPROVED; this pass covers only the 2026-11-30 amendment.
