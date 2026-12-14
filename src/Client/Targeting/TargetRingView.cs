using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace IronGrind.Client.Targeting
{
    /// <summary>
    /// The flat ring on the ground under the target (quick spec <c>selection-ring-2026-12-14</c>): one GameObject with one
    /// generated mesh of outer radius 1, scaled to the size needed. It is not a child of any entity view, so pooled views stay
    /// untouched and the ring never widens a mob's touch area. Created on the first <see cref="Show"/>, and again if a scene
    /// unload destroyed it.
    /// </summary>
    public sealed class TargetRingView : IDisposable
    {
        /// <summary>Straight pieces that make up the circle.</summary>
        internal const int SEGMENTS = 48;

        private const string OBJECT_NAME = "TargetRing";

        private readonly Material _material;
        private readonly float _thickness;
        private GameObject _go;
        private Transform _transform;
        private Mesh _mesh;
        private bool _disposed;

        /// <summary>Creates the view; no GameObject yet.</summary>
        /// <param name="material">The ring's material (shared, not copied).</param>
        /// <param name="thickness">Width of the band as a fraction of the outer radius, in (0, 1].</param>
        /// <exception cref="ArgumentNullException"><paramref name="material"/> is missing.</exception>
        public TargetRingView(Material material, float thickness)
        {
            // Unity null check on purpose: a destroyed material is as unusable as a missing one.
            _material = material != null ? material : throw new ArgumentNullException(nameof(material));
            _thickness = thickness;
        }

        /// <summary>True while the ring is shown.</summary>
        public bool IsVisible => _go != null && _go.activeSelf;

        /// <summary>The ring's object; null before the first <see cref="Show"/> (tests).</summary>
        internal GameObject Instance => _go;

        /// <summary>Shows the ring, or moves it when it is already shown.</summary>
        /// <param name="center">Center of the ring, in world space.</param>
        /// <param name="radius">Outer radius in metres.</param>
        public void Show(Vector3 center, float radius)
        {
            if (_disposed)
            {
                return;
            }

            if (_go == null)
            {
                Create();
            }

            _transform.position = center;
            _transform.localScale = new Vector3(radius, 1f, radius);
            if (!_go.activeSelf)
            {
                _go.SetActive(true);
            }
        }

        /// <summary>Hides the ring.</summary>
        public void Hide()
        {
            if (IsVisible)
            {
                _go.SetActive(false);
            }
        }

        /// <summary>Destroys the ring and its mesh. Idempotent.</summary>
        public void Dispose()
        {
            _disposed = true;
            DestroyObject(_go);
            DestroyObject(_mesh);
            _go = null;
            _mesh = null;
        }

        private void Create()
        {
            if (_mesh == null)
            {
                _mesh = BuildMesh(_thickness);
            }

            _go = new GameObject(OBJECT_NAME);
            _go.SetActive(false);
            _transform = _go.transform;
            _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            MeshRenderer renderer = _go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        /// <summary>Builds a flat band on XZ that faces up, with outer radius 1.</summary>
        /// <param name="thickness">Width of the band as a fraction of the radius.</param>
        /// <returns>The mesh; the caller destroys it.</returns>
        internal static Mesh BuildMesh(float thickness)
        {
            float inner = 1f - Mathf.Clamp01(thickness);
            var vertices = new Vector3[SEGMENTS * 2];
            var normals = new Vector3[SEGMENTS * 2];
            var triangles = new int[SEGMENTS * 6];
            for (int i = 0; i < SEGMENTS; i++)
            {
                float angle = i * 2f * Mathf.PI / SEGMENTS;
                var direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                int innerNow = i * 2;
                int outerNow = innerNow + 1;
                int innerNext = (i + 1) % SEGMENTS * 2;
                int outerNext = innerNext + 1;
                vertices[innerNow] = direction * inner;
                vertices[outerNow] = direction;
                normals[innerNow] = Vector3.up;
                normals[outerNow] = Vector3.up;

                int t = i * 6;
                triangles[t] = innerNow;
                triangles[t + 1] = innerNext;
                triangles[t + 2] = outerNow;
                triangles[t + 3] = outerNow;
                triangles[t + 4] = innerNext;
                triangles[t + 5] = outerNext;
            }

            var mesh = new Mesh { name = OBJECT_NAME, vertices = vertices, normals = normals, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void DestroyObject(Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
