using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.Client.Catalog
{
    /// <summary>
    /// The binding menu's content (Client State Mirror Story 005; combat-ui.md CR-CUI-12): the local class's skills from
    /// <see cref="IClassRegistry.GetClassSkills"/> (the menu sorts them by unlock level) and every potion item in the
    /// <see cref="PotionCatalog"/> order (HP before MP, Small → Medium → Large).
    /// </summary>
    /// <remarks>
    /// Both lists are built once: the class skills at construction, the potions at construction or, if the item database
    /// is not ready yet, when it raises <c>OnDatabaseReady</c> (empty until then). Reading them allocates nothing.
    /// Main thread only.
    /// </remarks>
    public sealed class ClientBindingMenuCatalog : IBindingMenuCatalog, IDisposable
    {
        private const string LOG_PREFIX = "[ClientBindingMenuCatalog]";

        private readonly IItemDatabase _items;
        private readonly PotionCatalog _potions = new PotionCatalog();
        private bool _subscribed;

        /// <summary>Creates the catalog for the local class <paramref name="localClassType"/>.</summary>
        /// <param name="classes">The class registry (Foundation).</param>
        /// <param name="items">The item database.</param>
        /// <param name="localClassType">The local player's class (<see cref="ClassType"/> as a byte).</param>
        /// <exception cref="ArgumentNullException"><paramref name="classes"/> or <paramref name="items"/> is null.</exception>
        public ClientBindingMenuCatalog(IClassRegistry classes, IItemDatabase items, byte localClassType)
        {
            if (classes == null)
            {
                throw new ArgumentNullException(nameof(classes));
            }

            _items = items ?? throw new ArgumentNullException(nameof(items));

            if (classes.TryGetClass(localClassType, out _))
            {
                ClassSkills = classes.GetClassSkills(localClassType);
            }
            else
            {
                ClassSkills = Array.Empty<SkillID>();
                Debug.LogWarning($"{LOG_PREFIX} unknown class {localClassType}; the binding menu shows no skills.");
            }

            if (_items.IsReady)
            {
                _potions.Build(_items);
            }
            else
            {
                _items.OnDatabaseReady += OnDatabaseReady;
                _subscribed = true;
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<SkillID> ClassSkills { get; }

        /// <inheritdoc />
        public IReadOnlyList<ItemID> PotionItems => _potions.Ordered;

        /// <summary>Stops waiting for the item database (if it was not ready at construction).</summary>
        public void Dispose()
        {
            Unsubscribe();
        }

        private void OnDatabaseReady()
        {
            Unsubscribe();
            _potions.Build(_items);
        }

        private void Unsubscribe()
        {
            if (_subscribed)
            {
                _subscribed = false;
                _items.OnDatabaseReady -= OnDatabaseReady;
            }
        }
    }
}
