using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// One pooled entity view (ADR-017 Decision 5; Entity Display Story 008). A plain component: no per-view <c>Update</c>;
    /// <see cref="EntityViewPool"/> rents it, applies its pose in one <c>LateUpdate</c> pass and swaps its renderers'
    /// <c>sharedMaterial</c> between alive and dead. Added by the pool to each instance; prefabs need not carry it.
    /// Spawn / death / despawn effects hook the registry's <c>Added</c> / <c>StateChanged</c> / <c>Removed</c> events, not this view.
    /// </summary>
    public sealed class EntityView : MonoBehaviour
    {
        private Renderer[] _renderers;
        private Material[] _prefabMaterials;
        private bool _deadShown;
        private bool _materialsApplied;

        /// <summary>The entity this view shows; 0 while pooled.</summary>
        public uint EntityId { get; private set; }

        /// <summary>The prefab this view was instantiated from (its pool).</summary>
        internal GameObject Prefab { get; private set; }

        /// <summary>The catalog entry whose materials the view shows; null while pooled.</summary>
        internal EntityVisualEntry Entry { get; private set; }

        /// <summary>Cached transform (pose writes).</summary>
        internal Transform CachedTransform { get; private set; }

        /// <summary>The renderers found at creation (tests).</summary>
        internal Renderer[] Renderers => _renderers;

        /// <summary>Caches the renderers and their prefab materials; called once after instantiation.</summary>
        /// <param name="prefab">The prefab this instance came from.</param>
        internal void Setup(GameObject prefab)
        {
            Prefab = prefab;
            CachedTransform = transform;
            _renderers = GetComponentsInChildren<Renderer>(true);
            _prefabMaterials = new Material[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                _prefabMaterials[i] = _renderers[i].sharedMaterial;
            }
        }

        /// <summary>Binds the view to an entity and an entry; the next <see cref="ShowDead"/> always writes the materials.</summary>
        /// <param name="entityId">The entity id.</param>
        /// <param name="entry">The catalog entry.</param>
        internal void Bind(uint entityId, EntityVisualEntry entry)
        {
            EntityId = entityId;
            Entry = entry;
            _materialsApplied = false;
        }

        /// <summary>Clears the binding when the view goes back to the pool.</summary>
        internal void Unbind()
        {
            EntityId = 0;
            Entry = null;
            _materialsApplied = false;
        }

        /// <summary>
        /// Shows the alive or dead shared material on every renderer (slot 0, <c>Renderer.sharedMaterial</c> only). Writes
        /// nothing when the state is already shown. Alive: the entry's alive material, else the prefab's own; dead: the
        /// entry's dead material, else alive.
        /// </summary>
        /// <param name="dead">True for the dead material.</param>
        internal void ShowDead(bool dead)
        {
            if (_materialsApplied && _deadShown == dead)
            {
                return;
            }

            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer renderer = _renderers[i];
                if (renderer == null)
                {
                    continue;
                }

                Material alive = Entry != null && Entry.AliveMaterial != null ? Entry.AliveMaterial : _prefabMaterials[i];
                Material material = dead && Entry != null && Entry.DeadMaterial != null ? Entry.DeadMaterial : alive;
                if (material != null)
                {
                    renderer.sharedMaterial = material;
                }
            }

            _deadShown = dead;
            _materialsApplied = true;
        }
    }
}
