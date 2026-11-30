using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// Pure logic of load step 5b (character-persistence.md CR-CP-3; quick spec action-bar-layout-save-2026-11-30 rule 2;
    /// Combat UI Story 002): first-fill when the saved column is NULL, per-slot validation otherwise. Never throws for data
    /// reasons; each correction is logged as a warning.
    /// </summary>
    public sealed class ActionBarLayoutResolver
    {
        private readonly IClassRegistry _classes;
        private readonly ISkillDefinitionSource _skills;
        private readonly IItemDatabase _items;

        private readonly struct SkillCandidate
        {
            public readonly uint Id;
            public readonly int UnlockLevel;
            public readonly int Order;

            public SkillCandidate(uint id, int unlockLevel, int order)
            {
                Id = id;
                UnlockLevel = unlockLevel;
                Order = order;
            }
        }

        private readonly struct PotionCandidate
        {
            public readonly uint Id;
            public readonly byte Effect;
            public readonly float Magnitude;

            public PotionCandidate(uint id, byte effect, float magnitude)
            {
                Id = id;
                Effect = effect;
                Magnitude = magnitude;
            }
        }

        /// <summary>Creates the resolver over the class roster, the skill roster and the item database.</summary>
        /// <exception cref="ArgumentNullException">A dependency is null.</exception>
        public ActionBarLayoutResolver(IClassRegistry classes, ISkillDefinitionSource skills, IItemDatabase items)
        {
            _classes = classes ?? throw new ArgumentNullException(nameof(classes));
            _skills = skills ?? throw new ArgumentNullException(nameof(skills));
            _items = items ?? throw new ArgumentNullException(nameof(items));
        }

        /// <summary>Resolves the layout a character starts the session with.</summary>
        /// <param name="id">The character (for log lines).</param>
        /// <param name="classType">Raw class type.</param>
        /// <param name="level">Character level (first-fill only offers skills unlocked at this level).</param>
        /// <param name="saved">The stored 41-byte column; null = no saved layout (first-fill).</param>
        /// <param name="bagItems">The 20 bag slots' items (first-fill); may be null.</param>
        /// <param name="bagCounts">The 20 bag slots' stack counts, parallel to <paramref name="bagItems"/>; may be null.</param>
        /// <returns>The layout and what happened.</returns>
        public ActionBarLayoutResolution Resolve(CharacterID id, byte classType, int level, byte[] saved, ItemID[] bagItems, int[] bagCounts)
        {
            return saved == null
                ? FirstFill(classType, level, bagItems, bagCounts)
                : Validate(id, classType, saved);
        }

        private ActionBarLayoutResolution FirstFill(byte classType, int level, ItemID[] bagItems, int[] bagCounts)
        {
            var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            int used = AppendUnlockedSkills(slots, classType, level);
            if (used < ActionBarLayout.SLOT_COUNT && bagItems != null && bagCounts != null)
            {
                AppendPotions(slots, used, bagItems, bagCounts);
            }

            return new ActionBarLayoutResolution(new ActionBarLayout(slots, false), true, 0);
        }

        // First-fill, skills: the class's skills unlocked at this level, from slot 0. Returns the number of slots used.
        private int AppendUnlockedSkills(ActionSlot[] slots, byte classType, int level)
        {
            IReadOnlyList<SkillID> classSkills = _classes.GetClassSkills(classType);
            var unlocked = new List<SkillCandidate>();
            for (int i = 0; i < classSkills.Count; i++)
            {
                if (_skills.TryGetDefinition(classSkills[i], out SkillDefinition def) && level >= def.UnlockLevel)
                {
                    unlocked.Add(new SkillCandidate(classSkills[i].Value, def.UnlockLevel, i));
                }
            }

            // Unlock level ascending; the authored order breaks ties (a total order, so the unstable sort is deterministic).
            unlocked.Sort((a, b) =>
            {
                int c = a.UnlockLevel.CompareTo(b.UnlockLevel);
                return c != 0 ? c : a.Order.CompareTo(b.Order);
            });
            int used = 0;
            for (int i = 0; i < unlocked.Count && used < ActionBarLayout.SLOT_COUNT; i++)
            {
                slots[used++] = new ActionSlot(ActionSlotKind.Skill, unlocked[i].Id);
            }

            return used;
        }

        // First-fill, potions: each distinct HP / MP restorer in the bag, into the next Empty slots after the skills.
        private void AppendPotions(ActionSlot[] slots, int used, ItemID[] bagItems, int[] bagCounts)
        {
            var potions = new List<PotionCandidate>();
            var seen = new HashSet<uint>();
            int n = Math.Min(bagItems.Length, bagCounts.Length);
            for (int i = 0; i < n; i++)
            {
                if (bagCounts[i] <= 0 || bagItems[i] == ItemID.Invalid || !seen.Add(bagItems[i].RawValue))
                {
                    continue;
                }

                ItemDefinition item = _items.GetItem(bagItems[i]);
                if (item == null || item.ConsumableData == null)
                {
                    continue;
                }

                EffectType effect = item.ConsumableData.EffectType;
                if (effect == EffectType.RestoreHP || effect == EffectType.RestoreMP)
                {
                    potions.Add(new PotionCandidate(bagItems[i].RawValue, (byte)effect, item.ConsumableData.EffectMagnitude));
                }
            }

            // HP before MP (RestoreHP = 0, RestoreMP = 1), then Small -> Medium -> Large. The Item Database has no potion
            // tier field, so the effect magnitude is the tier proxy (it rises with the tier); the item id breaks ties.
            potions.Sort((a, b) =>
            {
                int c = a.Effect.CompareTo(b.Effect);
                if (c != 0)
                {
                    return c;
                }

                c = a.Magnitude.CompareTo(b.Magnitude);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            for (int i = 0; i < potions.Count && used < ActionBarLayout.SLOT_COUNT; i++)
            {
                slots[used++] = new ActionSlot(ActionSlotKind.Potion, potions[i].Id);
            }
        }

        private ActionBarLayoutResolution Validate(CharacterID id, byte classType, byte[] saved)
        {
            if (!ActionBarLayoutBodyCodec.TryDecode(saved, out ActionBarLayout decoded, out ActionBarStructuralCheck check))
            {
                Debug.LogWarning("[ActionBar] Saved layout of " + id + " has " + saved.Length + " bytes, expected "
                    + ActionBarLayout.BODY_SIZE + "; every slot reset to Empty.");
                return new ActionBarLayoutResolution(ActionBarLayout.Default, false, 1);
            }

            return ValidateSlots(id, classType, in decoded, check);
        }

        /// <summary>
        /// Validates a layout a client sent in <c>SetActionBarLayout</c> (quick spec action-bar-layout-save-2026-11-30 rule 4;
        /// Combat UI Story 003) with the load-time rules: invalid slots become Empty, an invalid flag byte becomes collapsed.
        /// Logs nothing: the caller logs one line with <see cref="ActionBarLayoutResolution.CorrectionCount"/>.
        /// </summary>
        /// <param name="classType">The character's current class type.</param>
        /// <param name="decoded">The decoded layout.</param>
        /// <param name="check">The structural check returned by the decode.</param>
        /// <returns>The corrected layout (never first-filled) and the number of corrections.</returns>
        public ActionBarLayoutResolution ValidateClientLayout(byte classType, in ActionBarLayout decoded, ActionBarStructuralCheck check)
        {
            return ValidateSlots(null, classType, in decoded, check);
        }

        // Shared by load (logFor set: one warning per correction) and the client message (logFor null: no per-slot log).
        private ActionBarLayoutResolution ValidateSlots(CharacterID? logFor, byte classType, in ActionBarLayout decoded,
            ActionBarStructuralCheck check)
        {
            IReadOnlyList<SkillID> classSkills = _classes.GetClassSkills(classType);
            var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            int corrections = 0;
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = decoded[i];
                string reason = SlotRejectReason(slot, check.IsSlotInvalid(i), classSkills, classType);
                if (reason != null)
                {
                    corrections++;
                    if (logFor.HasValue)
                    {
                        Debug.LogWarning("[ActionBar] Saved layout of " + logFor.Value + " slot " + i + " reset to Empty: " + reason + ".");
                    }

                    slots[i] = ActionSlot.Empty;
                }
                else
                {
                    slots[i] = slot;
                }
            }

            if (check.FlagInvalid)
            {
                corrections++;
                if (logFor.HasValue)
                {
                    Debug.LogWarning("[ActionBar] Saved layout of " + logFor.Value + " has an invalid expanded flag byte; reset to collapsed.");
                }
            }

            return new ActionBarLayoutResolution(new ActionBarLayout(slots, decoded.BarIsExpanded && !check.FlagInvalid), false, corrections);
        }

        // Why a saved slot is reset to Empty, or null when it is kept.
        private string SlotRejectReason(ActionSlot slot, bool structurallyInvalid, IReadOnlyList<SkillID> classSkills, byte classType)
        {
            if (structurallyInvalid)
            {
                return "structurally invalid (kind " + (byte)slot.Kind + ", id " + slot.Id + ")";
            }

            if (slot.Kind == ActionSlotKind.Skill)
            {
                // A skill of the class is kept even while locked (EC-CUI-2).
                return ContainsSkill(classSkills, slot.Id) ? null : "skill " + slot.Id + " is not a skill of class " + classType;
            }

            // Stock is not checked: a potion at 0 stock is kept (consumable-use-system EC-10).
            return slot.Kind == ActionSlotKind.Potion ? PotionRejectReason(slot.Id) : null;
        }

        private static bool ContainsSkill(IReadOnlyList<SkillID> skills, uint id)
        {
            for (int i = 0; i < skills.Count; i++)
            {
                if (skills[i].Value == id)
                {
                    return true;
                }
            }

            return false;
        }

        private string PotionRejectReason(uint itemId)
        {
            ItemDefinition item = _items.GetItem(new ItemID(itemId));
            if (item == null)
            {
                return "item " + itemId + " does not exist";
            }

            if (item.ConsumableData == null)
            {
                return "item " + itemId + " has no consumable data";
            }

            EffectType effect = item.ConsumableData.EffectType;
            return effect == EffectType.RestoreHP || effect == EffectType.RestoreMP
                ? null
                : "item " + itemId + " is not an HP or MP restorer";
        }
    }
}
