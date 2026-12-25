using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArcPractice.Gameplay3D
{
    /// <summary>
    /// Reusable zero-GC dynamic triangle mesh builder for per-frame sorted 3D notes, arcs, shadows, and VFX.
    /// Guarantees exact submission-order rendering for transparent faces (e.g. Affdata.Core ArcRenderOrder).
    /// </summary>
    public sealed class DynamicMeshBatch
    {
        private readonly List<Vector3> _vertices = new List<Vector3>(2048);
        private readonly List<Vector2> _uvs = new List<Vector2>(2048);
        private readonly List<Color32> _colors = new List<Color32>(2048);
        private readonly List<int> _indices = new List<int>(3072);

        public Mesh Mesh { get; }
        public int VertexCount => _vertices.Count;
        public bool HasGeometry => _indices.Count > 0;

        public DynamicMeshBatch(string name)
        {
            Mesh = new Mesh
            {
                name = name,
                indexFormat = IndexFormat.UInt32
            };
            Mesh.MarkDynamic();
        }

        public void Clear()
        {
            _vertices.Clear();
            _uvs.Clear();
            _colors.Clear();
            _indices.Clear();
        }

        public void AddTriangle(
            Vector3 p0, Vector2 uv0, Color32 c0,
            Vector3 p1, Vector2 uv1, Color32 c1,
            Vector3 p2, Vector2 uv2, Color32 c2)
        {
            int start = _vertices.Count;
            _vertices.Add(p0);
            _vertices.Add(p1);
            _vertices.Add(p2);
            _uvs.Add(uv0);
            _uvs.Add(uv1);
            _uvs.Add(uv2);
            _colors.Add(c0);
            _colors.Add(c1);
            _colors.Add(c2);
            _indices.Add(start);
            _indices.Add(start + 1);
            _indices.Add(start + 2);
        }

        public void AddQuad(
            Vector3 p0, Vector2 uv0, Color32 c0,
            Vector3 p1, Vector2 uv1, Color32 c1,
            Vector3 p2, Vector2 uv2, Color32 c2,
            Vector3 p3, Vector2 uv3, Color32 c3)
        {
            int start = _vertices.Count;
            _vertices.Add(p0);
            _vertices.Add(p1);
            _vertices.Add(p2);
            _vertices.Add(p3);
            _uvs.Add(uv0);
            _uvs.Add(uv1);
            _uvs.Add(uv2);
            _uvs.Add(uv3);
            _colors.Add(c0);
            _colors.Add(c1);
            _colors.Add(c2);
            _colors.Add(c3);
            _indices.Add(start);
            _indices.Add(start + 1);
            _indices.Add(start + 2);
            _indices.Add(start);
            _indices.Add(start + 2);
            _indices.Add(start + 3);
        }

        public void AddQuad(
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3,
            Color32 color)
        {
            AddQuad(p0, uv0, color, p1, uv1, color, p2, uv2, color, p3, uv3, color);
        }

        public void Upload()
        {
            Mesh.Clear(keepVertexLayout: false);
            if (_indices.Count == 0) return;

            Mesh.SetVertices(_vertices);
            Mesh.SetUVs(0, _uvs);
            Mesh.SetColors(_colors);
            Mesh.SetTriangles(_indices, 0, calculateBounds: false);
            Mesh.bounds = new Bounds(new Vector3(0f, 3f, -45f), new Vector3(60f, 30f, 140f));
        }

        public void Dispose()
        {
            if (Mesh != null)
                Object.Destroy(Mesh);
        }
    }
}
