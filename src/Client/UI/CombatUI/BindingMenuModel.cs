using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    /// <summary>What a tap in the binding menu does (<see cref="BindingMenuModel"/>).</summary>
    public enum BindingMenuTapKind : byte
    {
        /// <summary>Nothing (menu closed, unknown cell).</summary>
        None = 0,

        /// <summary>The cell is now selected: show its ring and caption.</summary>
        Selected = 1,

        /// <summary>Bind <see cref="BindingMenuTap.Binding"/> to the slot, close the menu, pop the slot, send the layout.</summary>
        Bind = 2,

        /// <summary>Close with no change and no layout send (the slot already holds it).</summary>
        CloseNoChange = 3,
    }

    /// <summary>The result of a binding menu tap.</summary>
    public readonly struct BindingMenuTap
    {
        /// <summary>What to do.</summary>
        public readonly BindingMenuTapKind Kind;

        /// <summary>The binding for <see cref="BindingMenuTapKind.Bind"/> (<see cref="ActionSlot.Empty"/> clears).</summary>
        public readonly ActionSlot Binding;

        /// <summary>Creates a result.</summary>
        public BindingMenuTap(BindingMenuTapKind kind, ActionSlot binding)
        {
            Kind = kind;
            Binding = binding;
        }
    }

    /// <summary>
    /// The binding menu's content and selection (Combat UI Story 008 AC-2 / AC-3; combat-ui.md CR-CUI-12, action-bar.md
    /// Component Inventory, Interaction Map). Pure, no UI: <c>BindingMenuView</c> renders it.
    /// </summary>
    /// <remarks>
    /// <para>Cells: skills are cells 0 to <see cref="MAX_SKILLS"/> − 1 (unlock order: unlock level, then catalog order on
    /// ties); potions are cells <see cref="MAX_SKILLS"/> onwards (catalog order, stock &gt; 0, plus the slot's own potion at
    /// 0). Locked skills are listed and bindable (CR-CUI-14).</para>
    /// <para>Two-tap selection: the first tap on a cell selects it; a second tap on the selected cell binds it — or closes
    /// with no change when the slot already holds it. The selection is kept by binding, so a <see cref="Refresh"/> after a
    /// server layout keeps it while the item is still listed. No allocation after construction.</para>
    /// </remarks>
    public sealed class BindingMenuModel
    {
        /// <summary>Skill cells (10 class skills, CR-CUI-3).</summary>
        public const int MAX_SKILLS = 10;

        /// <summary>Potion cells: one row of 6 (HP and MP × Small, Medium, Large).</summary>
        public const int MAX_POTIONS = 6;

        /// <summary>All cells.</summary>
        public const int CELL_COUNT = MAX_SKILLS + MAX_POTIONS;

        private readonly SkillID[] _skills = new SkillID[MAX_SKILLS];
        private readonly int[] _skillLevels = new int[MAX_SKILLS];
        private readonly ItemID[] _potions = new ItemID[MAX_POTIONS];
        private readonly int[] _potionStock = new int[MAX_POTIONS];
        private ActionSlot _selected;
        private bool _hasSelection;

        /// <summary>True between <see cref="Open"/> and <see cref="Close"/>.</summary>
        public bool IsOpen { get; private set; }

        /// <summary>The slot being set (0–7); −1 when closed.</summary>
        public int SlotIndex { get; private set; } = -1;

        /// <summary>Listed skills (cells 0 to SkillCount − 1).</summary>
        public int SkillCount { get; private set; }

        /// <summary>Listed potions (cells <see cref="MAX_SKILLS"/> to <see cref="MAX_SKILLS"/> + PotionCount − 1).</summary>
        public int PotionCount { get; private set; }

        /// <summary>True when no potion is listed: the row shows "No potions in your bag.".</summary>
        public bool ShowNoPotions => PotionCount == 0;

        /// <summary>The selected cell, or −1.</summary>
        public int SelectedCell => _hasSelection ? FindCell(_selected) : -1;

        /// <summary>The selected binding (valid when <see cref="SelectedCell"/> ≥ 0).</summary>
        public ActionSlot SelectedBinding => _selected;

        /// <summary>The skill in skill cell <paramref name="index"/>.</summary>
        public SkillID GetSkill(int index) => _skills[index];

        /// <summary>The potion in potion position <paramref name="index"/> (cell <see cref="MAX_SKILLS"/> + index).</summary>
        public ItemID GetPotion(int index) => _potions[index];

        /// <summary>The stock of the potion in position <paramref name="index"/> when the content was built.</summary>
        public int GetPotionStock(int index) => _potionStock[index];

        /// <summary>The cell of potion position <paramref name="index"/>.</summary>
        public static int PotionCell(int index) => MAX_SKILLS + index;

        /// <summary>The binding cell <paramref name="cell"/> stands for; <see cref="ActionSlot.Empty"/> for an unlisted cell.</summary>
        public ActionSlot CellBinding(int cell)
        {
            if (cell >= 0 && cell < SkillCount)
            {
                return new ActionSlot(ActionSlotKind.Skill, _skills[cell].Value);
            }

            int potion = cell - MAX_SKILLS;
            if (potion >= 0 && potion < PotionCount)
            {
                return new ActionSlot(ActionSlotKind.Potion, _potions[potion].RawValue);
            }

            return ActionSlot.Empty;
        }

        /// <summary>Opens the menu for slot <paramref name="slotIndex"/> with no selection and builds its content.</summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="slotIndex"/> is outside 0–7.</exception>
        /// <exception cref="ArgumentNullException">A source is null.</exception>
        public void Open(int slotIndex, in ActionBarLayout layout, IBindingMenuCatalog catalog, ILocalSkillStateView skills,
            ILocalPotionStateView potions)
        {
            if (slotIndex < 0 || slotIndex >= ActionBarLayout.SLOT_COUNT)
            {
                throw new ArgumentOutOfRangeException(nameof(slotIndex), slotIndex, "Slot index must be 0-7.");
            }

            SlotIndex = slotIndex;
            IsOpen = true;
            _hasSelection = false;
            Build(in layout, catalog, skills, potions);
        }

        /// <summary>
        /// Rebuilds the content from <paramref name="layout"/> (server layout while open). Keeps the selection while its
        /// item is still listed. Does nothing when closed.
        /// </summary>
        public void Refresh(in ActionBarLayout layout, IBindingMenuCatalog catalog, ILocalSkillStateView skills,
            ILocalPotionStateView potions)
        {
            if (!IsOpen)
            {
                return;
            }

            Build(in layout, catalog, skills, potions);
            if (_hasSelection && FindCell(_selected) < 0)
            {
                _hasSelection = false;
            }
        }

        /// <summary>A tap on cell <paramref name="cell"/>: select it, or bind it on the second tap.</summary>
        public BindingMenuTap TapCell(int cell, in ActionBarLayout layout)
        {
            if (!IsOpen)
            {
                return default;
            }

            bool listed = (cell >= 0 && cell < SkillCount) || (cell >= MAX_SKILLS && cell < MAX_SKILLS + PotionCount);
            if (!listed)
            {
                return default;
            }

            ActionSlot binding = CellBinding(cell);
            if (!_hasSelection || !_selected.Equals(binding))
            {
                _selected = binding;
                _hasSelection = true;
                return new BindingMenuTap(BindingMenuTapKind.Selected, binding);
            }

            return Commit(binding, in layout);
        }

        /// <summary>[Empty slot]: clears the slot, or closes with no change when it is already empty.</summary>
        public BindingMenuTap TapEmptySlot(in ActionBarLayout layout) =>
            IsOpen ? Commit(ActionSlot.Empty, in layout) : default;

        /// <summary>Closes the menu and drops the selection.</summary>
        public void Close()
        {
            IsOpen = false;
            SlotIndex = -1;
            _hasSelection = false;
        }

        private BindingMenuTap Commit(ActionSlot binding, in ActionBarLayout layout)
        {
            BindingMenuTapKind kind = layout[SlotIndex].Equals(binding) ? BindingMenuTapKind.CloseNoChange : BindingMenuTapKind.Bind;
            return new BindingMenuTap(kind, binding);
        }

        private void Build(in ActionBarLayout layout, IBindingMenuCatalog catalog, ILocalSkillStateView skills,
            ILocalPotionStateView potions)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (skills == null) throw new ArgumentNullException(nameof(skills));
            if (potions == null) throw new ArgumentNullException(nameof(potions));

            BuildSkills(catalog.ClassSkills, skills);
            BuildPotions(catalog.PotionItems, potions, layout[SlotIndex]);
        }

        private void BuildSkills(IReadOnlyList<SkillID> classSkills, ILocalSkillStateView skills)
        {
            int count = 0;
            int available = classSkills?.Count ?? 0;
            for (int i = 0; i < available && count < MAX_SKILLS; i++)
            {
                SkillID id = classSkills[i];
                int level = skills.GetUnlockLevel(id);

                // Stable insertion sort by unlock level (≤ 10 entries, no allocation).
                int at = count;
                while (at > 0 && _skillLevels[at - 1] > level)
                {
                    _skills[at] = _skills[at - 1];
                    _skillLevels[at] = _skillLevels[at - 1];
                    at--;
                }

                _skills[at] = id;
                _skillLevels[at] = level;
                count++;
            }

            SkillCount = count;
        }

        private void BuildPotions(IReadOnlyList<ItemID> potionItems, ILocalPotionStateView potions, ActionSlot own)
        {
            bool ownIsPotion = own.Kind == ActionSlotKind.Potion;
            bool ownListed = false;
            int count = 0;
            int available = potionItems?.Count ?? 0;
            for (int i = 0; i < available && count < MAX_POTIONS; i++)
            {
                ItemID id = potionItems[i];
                int stock = potions.GetStock(id);
                bool isOwn = ownIsPotion && id.RawValue == own.Id;
                if (stock > 0 || isOwn)
                {
                    _potions[count] = id;
                    _potionStock[count] = stock;
                    count++;
                    ownListed |= isOwn;
                }
            }

            // The slot's own potion is always offered, even when the catalog does not list it.
            if (ownIsPotion && !ownListed && count < MAX_POTIONS)
            {
                var id = new ItemID(own.Id);
                _potions[count] = id;
                _potionStock[count] = potions.GetStock(id);
                count++;
            }

            PotionCount = count;
        }

        private int FindCell(ActionSlot binding)
        {
            if (binding.Kind == ActionSlotKind.Skill)
            {
                for (int i = 0; i < SkillCount; i++)
                {
                    if (_skills[i].Value == binding.Id) return i;
                }
            }
            else if (binding.Kind == ActionSlotKind.Potion)
            {
                for (int i = 0; i < PotionCount; i++)
                {
                    if (_potions[i].RawValue == binding.Id) return PotionCell(i);
                }
            }

            return -1;
        }
    }
}
