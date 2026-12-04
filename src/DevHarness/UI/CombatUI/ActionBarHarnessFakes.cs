using System;
using System.Collections.Generic;
using UnityEngine;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    // Fake views for the action bar manual test harness (Combat UI Story 007, AC-8). Editor-only (DevHarness asmdef).

    /// <summary>Server layout view the harness sets directly.</summary>
    internal sealed class HarnessServerBar : ILocalActionBarView
    {
        public ActionBarLayout Layout { get; private set; }

        public event Action LayoutChanged;

        /// <summary>Simulates a server <c>ActionBarLayout</c> push.</summary>
        public void Push(in ActionBarLayout layout)
        {
            Layout = layout;
            LayoutChanged?.Invoke();
        }
    }

    /// <summary>Skill state the harness sets per skill id.</summary>
    internal sealed class HarnessSkills : ILocalSkillStateView
    {
        private sealed class Entry
        {
            public bool Unlocked = true;
            public bool HasCooldown;
            public uint ExpiryTick;
            public int CooldownTicks;
            public int UnlockLevel = 1;
            public TargetConstraint Constraint = TargetConstraint.Self;
        }

        private readonly Dictionary<SkillID, Entry> _entries = new Dictionary<SkillID, Entry>();

        /// <summary>Back to all unlocked, no cooldowns (preset reset).</summary>
        public void Clear() => _entries.Clear();

        public void SetUnlocked(SkillID id, bool unlocked, int unlockLevel)
        {
            Entry e = Get(id);
            e.Unlocked = unlocked;
            e.UnlockLevel = unlockLevel;
        }

        public void StartCooldown(SkillID id, uint nowTick, int cooldownTicks)
        {
            Entry e = Get(id);
            e.HasCooldown = true;
            e.CooldownTicks = cooldownTicks;
            e.ExpiryTick = nowTick + (uint)cooldownTicks;
        }

        public bool IsUnlocked(SkillID skillId) => !_entries.TryGetValue(skillId, out Entry e) || e.Unlocked;
        public bool HasCooldownData(SkillID skillId) => _entries.TryGetValue(skillId, out Entry e) && e.HasCooldown;
        public uint GetCooldownExpiryTick(SkillID skillId) => _entries.TryGetValue(skillId, out Entry e) ? e.ExpiryTick : 0u;
        public int GetCooldownTicks(SkillID skillId) => _entries.TryGetValue(skillId, out Entry e) ? e.CooldownTicks : 0;
        public int GetUnlockLevel(SkillID skillId) => _entries.TryGetValue(skillId, out Entry e) ? e.UnlockLevel : 1;
        public TargetConstraint GetTargetConstraint(SkillID skillId) =>
            _entries.TryGetValue(skillId, out Entry e) ? e.Constraint : TargetConstraint.Self;

        private Entry Get(SkillID id)
        {
            if (!_entries.TryGetValue(id, out Entry e))
            {
                e = new Entry();
                _entries[id] = e;
            }

            return e;
        }
    }

    /// <summary>Dead flag toggled by a harness button.</summary>
    internal sealed class HarnessDeath : ILocalDeathStateView
    {
        public bool IsDeadOrRespawning { get; private set; }

        public event Action DeathStateChanged;

        public void Set(bool dead)
        {
            IsDeadOrRespawning = dead;
            DeathStateChanged?.Invoke();
        }
    }

    /// <summary>Server tick advancing at <see cref="NgoSharedSettings.TICK_RATE"/> from <c>Time.time</c>.</summary>
    internal sealed class HarnessClock : IClientTickClock
    {
        private const uint START_TICK = 1000u;

        public uint CurrentTick => START_TICK + (uint)(Time.time * NgoSharedSettings.TICK_RATE);
    }

    /// <summary>Reduce Motion toggle.</summary>
    internal sealed class HarnessReduceMotion : IReduceMotionSource
    {
        public bool IsReduceMotionOn { get; set; }
    }

    /// <summary>Placeholder icons: one flat-colour sprite per id; names "Skill {id}" (or an override) / the item's display name.</summary>
    internal sealed class HarnessPresentation : IActionSlotPresentationSource, IDisposable
    {
        private const int ICON_PIXELS = 40;
        private readonly Dictionary<uint, string> _skillNameOverrides = new Dictionary<uint, string>();
        private readonly Dictionary<uint, Sprite> _skillIcons = new Dictionary<uint, Sprite>();
        private readonly Dictionary<uint, Sprite> _itemIcons = new Dictionary<uint, Sprite>();
        private readonly Dictionary<uint, string> _tiers = new Dictionary<uint, string>();
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();

        public void AddSkill(uint id, Color color) => _skillIcons[id] = MakeSprite(color);

        public void AddPotion(uint itemId, Color color, string tier)
        {
            _itemIcons[itemId] = MakeSprite(color);
            _tiers[itemId] = tier;
        }

        public Sprite GetSkillIcon(SkillID skillId) => _skillIcons.TryGetValue(skillId.Value, out Sprite s) ? s : null;
        /// <summary>Overrides a skill's name; null restores "Skill {id}"; empty tests the fallback string (Story 007b).</summary>
        public void SetSkillName(uint id, string name)
        {
            if (name == null) _skillNameOverrides.Remove(id);
            else _skillNameOverrides[id] = name;
        }

        public string GetSkillName(SkillID skillId)
        {
            if (_skillNameOverrides.TryGetValue(skillId.Value, out string name)) return name;
            return _skillIcons.ContainsKey(skillId.Value) ? "Skill " + skillId.Value : null;
        }
        public Sprite GetItemIcon(ItemID itemId) => _itemIcons.TryGetValue(itemId.RawValue, out Sprite s) ? s : null;
        public string GetPotionTierLabel(ItemID itemId) => _tiers.TryGetValue(itemId.RawValue, out string t) ? t : null;

        public void Dispose()
        {
            foreach (UnityEngine.Object o in _created)
            {
                UnityEngine.Object.Destroy(o);
            }

            _created.Clear();
        }

        private Sprite MakeSprite(Color color)
        {
            var tex = new Texture2D(ICON_PIXELS, ICON_PIXELS, TextureFormat.RGBA32, false);
            var pixels = new Color32[ICON_PIXELS * ICON_PIXELS];
            Color32 c = color;
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = c;
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, ICON_PIXELS, ICON_PIXELS), new Vector2(0.5f, 0.5f));
            _created.Add(tex);
            _created.Add(sprite);
            return sprite;
        }
    }

    /// <summary>No target, solo by default (party toggled by a harness button, Story 007b), HP / MP at half.</summary>
    internal sealed class HarnessWorld : ILocalTargetView, ILocalPartyView, ILocalResourceView
    {
        public uint HostileTargetId => 0u;
        public uint FriendlyTargetId => 0u;
        public uint LocalPlayerEntityId => 1u;
        public bool IsInParty { get; set; }
        public int CurrentHP => 50;
        public int MaxHP => 100;
        public int CurrentMP => 50;
        public int MaxMP => 100;
    }

    /// <summary>
    /// Chat line and MP bar flash sinks (Story 007b AC-6): each call goes to the Console and to an on-screen log of the
    /// last <see cref="MAX_LINES"/> lines.
    /// </summary>
    internal sealed class HarnessFeedbackLog : ILocalChatLineSink, IMpBarFlashSink
    {
        private const int MAX_LINES = 6;
        private readonly Queue<string> _lines = new Queue<string>();

        public HarnessFeedbackLog(UnityEngine.UIElements.Label label) => Label = label;

        public UnityEngine.UIElements.Label Label { get; }

        public void AddLocalLine(string text) => Append($"[chat] {text}");

        public void FlashMpBar(int durationMs) => Append($"[MP bar flash] {durationMs} ms");

        /// <summary>Adds a harness line (taps, server results).</summary>
        public void Append(string line)
        {
            string stamped = $"{Time.time:F2}s {line}";
            Debug.Log($"[ActionBarHarness] {stamped}");
            _lines.Enqueue(stamped);
            while (_lines.Count > MAX_LINES) _lines.Dequeue();
            Label.text = string.Join("\n", _lines);
        }
    }

    /// <summary>Binding menu catalog (Story 008): skills 1 to <c>skillCount</c> and the six real potion items in display order.</summary>
    internal sealed class HarnessBindingMenuCatalog : IBindingMenuCatalog
    {
        public HarnessBindingMenuCatalog(uint skillCount, uint[] potionIds)
        {
            var skills = new SkillID[skillCount];
            for (uint i = 0; i < skillCount; i++) skills[i] = new SkillID(i + 1);
            var potions = new ItemID[potionIds.Length];
            for (int i = 0; i < potionIds.Length; i++) potions[i] = new ItemID(potionIds[i]);
            ClassSkills = skills;
            PotionItems = potions;
        }

        public IReadOnlyList<SkillID> ClassSkills { get; }

        public IReadOnlyList<ItemID> PotionItems { get; }
    }

    /// <summary>Auto-attack context the harness sets (Story 009): combat, prohibited and a beat counter.</summary>
    internal sealed class HarnessAutoAttack : ILocalAutoAttackView
    {
        public bool InCombat { get; set; }

        public bool Prohibited { get; set; }

        public bool IsInCombat => InCombat;

        public bool IsProhibited => Prohibited;

        public int BeatSerial { get; private set; }

        /// <summary>Simulates one Beat Event.</summary>
        public void Beat() => BeatSerial++;
    }

    /// <summary>Logs every outgoing request (layout sends are the AC-4 debounce evidence).</summary>
    internal sealed class HarnessSenders : ISkillCastRequestSender, ISkillCooldownPrediction, IActionBarLayoutSender,
        IUseItemRequestSender, IAutoAttackRequestSender, ITargetRequestSender
    {
        public void SendSetTarget(uint targetEntityId)
        {
            Debug.Log($"[ActionBarHarness] SetTarget target {targetEntityId}");
            Log?.Append($"SetTarget target {targetEntityId}");
        }

        public void SendSetAutoAttack(bool enabled)
        {
            Debug.Log($"[ActionBarHarness] SetAutoAttack enabled={enabled}");
            Log?.Append($"SetAutoAttack enabled={enabled}");
        }

        public int LayoutSendCount { get; private set; }

        /// <summary>Also receives each request (on-screen log, Story 007b AC-1 tap evidence).</summary>
        public HarnessFeedbackLog Log { get; set; }

        public void SendSkillCastRequest(SkillID skillId, uint targetEntityId)
        {
            Debug.Log($"[ActionBarHarness] SkillCastRequest skill {skillId.Value} target {targetEntityId}");
            Log?.Append($"SkillCastRequest skill {skillId.Value}");
        }

        public void Predict(SkillID skillId, uint expiryTick) { }

        public void Revert(SkillID skillId) { }

        public void SendLayout(in ActionBarLayout layout)
        {
            LayoutSendCount++;
            Debug.Log($"[ActionBarHarness] SetActionBarLayout #{LayoutSendCount} sent: expanded={layout.BarIsExpanded} at t={Time.time:F3}");
            Log?.Append($"SetActionBarLayout #{LayoutSendCount} sent");   // Story 008 AC-5 evidence
        }

        public void SendUseItemRequest(uint requestId, ItemID itemId)
        {
            Debug.Log($"[ActionBarHarness] UseItemRequest #{requestId} item {itemId.RawValue}");
            Log?.Append($"UseItemRequest #{requestId} item {itemId.RawValue}");
        }
    }
}
