using System.Collections.Generic;
using CompanionScan.Mapping;
using UnityEngine;
using UnityEngine.UI;

namespace CompanionScan.UI
{
    /// <summary>Draws a live, top-down room outline and scanned pins in a UI canvas.</summary>
    internal sealed class MinimapGraphic : MaskableGraphic
    {
        private const float ViewWidthMetres = 8f;
        private const float GridStepMetres = 1f;
        private const float BoundaryThickness = 3f;
        private const float GridThickness = 1f;
        private const int MaxPinMarkers = 256;

        private BoundaryProvider _boundaryProvider;
        private SpatialPinManager _pinManager;
        private Transform _viewer;
        private Vector2 _targetPositionXZ;
        private bool _showTarget;

        public void SetSources(BoundaryProvider boundaryProvider, SpatialPinManager pinManager, Transform viewer)
        {
            _boundaryProvider = boundaryProvider;
            _pinManager = pinManager;
            _viewer = viewer;
            SetVerticesDirty();
        }

        public void SetTargetPosition(Vector2 worldXZ, bool showTarget)
        {
            _targetPositionXZ = worldXZ;
            _showTarget = showTarget;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = GetPixelAdjustedRect();
            if (rect.width < 2f || rect.height < 2f)
            {
                return;
            }

            AddQuad(vh, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMax),
                new Color32(10, 17, 27, 255));

            float side = Mathf.Min(rect.width, rect.height) * 0.88f;
            float half = side * 0.5f;
            Vector2 center = rect.center;
            Rect mapRect = new Rect(center.x - half, center.y - half, side, side);
            Color gridColor = new Color32(38, 59, 74, 255);
            float pixelsPerMetre = side / ViewWidthMetres;

            for (float metres = -ViewWidthMetres * 0.5f; metres <= ViewWidthMetres * 0.5f; metres += GridStepMetres)
            {
                float offset = metres * pixelsPerMetre;
                AddLine(vh, new Vector2(center.x + offset, mapRect.yMin), new Vector2(center.x + offset, mapRect.yMax), GridThickness, gridColor);
                AddLine(vh, new Vector2(mapRect.xMin, center.y + offset), new Vector2(mapRect.xMax, center.y + offset), GridThickness, gridColor);
            }

            AddRectOutline(vh, mapRect, 2f, new Color32(76, 112, 132, 255));

            Transform viewer = _viewer != null ? _viewer : (Camera.main != null ? Camera.main.transform : null);
            Vector3 origin = viewer != null ? viewer.position : Vector3.zero;
            var boundary = _boundaryProvider != null ? _boundaryProvider.GetBoundaryWorldPoints() : new List<Vector3>();
            var pins = _pinManager != null ? _pinManager.Pins : null;

            if (boundary != null && boundary.Count >= 3)
            {
                DrawPath(vh, boundary, origin, center, pixelsPerMetre, mapRect, new Color32(54, 210, 177, 255), BoundaryThickness, true);
            }
            else if (pins != null && pins.Count >= 3)
            {
                var floor = FloorplanBuilder.BuildFloorPolygon(null, pins, origin.y);
                DrawPath(vh, floor, origin, center, pixelsPerMetre, mapRect, new Color32(54, 210, 177, 255), BoundaryThickness, true);
            }

            if (pins != null)
            {
                int shown = 0;
                for (int i = pins.Count - 1; i >= 0 && shown < MaxPinMarkers; i--)
                {
                    Vector2 point = ToMap(pins[i].position, origin, center, pixelsPerMetre);
                    if (mapRect.Contains(point))
                    {
                        AddCircle(vh, point, 5.5f, new Color32(255, 190, 82, 255), 10);
                        shown++;
                    }
                }
            }

            // The crosshair marks the selected export point; the blue dot and arrow mark the wearer.
            if (_showTarget)
            {
                Vector2 target = ToMap(new Vector3(_targetPositionXZ.x, origin.y, _targetPositionXZ.y),
                    origin, center, pixelsPerMetre);
                if (mapRect.Contains(target))
                {
                    AddLine(vh, target + Vector2.left * 12f, target + Vector2.right * 12f, 2.5f, Color.white);
                    AddLine(vh, target + Vector2.down * 12f, target + Vector2.up * 12f, 2.5f, Color.white);
                    AddCircle(vh, target, 4f, new Color32(255, 255, 255, 255), 12);
                }
            }

            AddCircle(vh, center, 5f, new Color32(82, 183, 255, 255), 12);

            Vector3 forward3 = viewer != null ? viewer.forward : Vector3.forward;
            Vector2 forward = new Vector2(forward3.x, forward3.z);
            if (forward.sqrMagnitude < 0.001f)
            {
                forward = Vector2.up;
            }
            forward.Normalize();
            Vector2 tip = center + forward * 32f;
            Vector2 back = center + forward * 13f;
            Vector2 sideVector = new Vector2(-forward.y, forward.x) * 9f;
            AddTriangle(vh, tip, back + sideVector, back - sideVector, new Color32(82, 183, 255, 255));
        }

        private void DrawPath(VertexHelper vh, IReadOnlyList<Vector3> points, Vector3 origin, Vector2 center,
            float pixelsPerMetre, Rect clip, Color color, float thickness, bool closed)
        {
            if (points == null || points.Count < 2)
            {
                return;
            }

            int segments = closed ? points.Count : points.Count - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector2 a = ToMap(points[i], origin, center, pixelsPerMetre);
                Vector2 b = ToMap(points[(i + 1) % points.Count], origin, center, pixelsPerMetre);
                if (ClipLine(ref a, ref b, clip))
                {
                    AddLine(vh, a, b, thickness, color);
                }
            }
        }

        private static Vector2 ToMap(Vector3 point, Vector3 origin, Vector2 center, float pixelsPerMetre)
        {
            Vector2 relative = new Vector2(point.x - origin.x, point.z - origin.z);
            return center + relative * pixelsPerMetre;
        }

        private static bool ClipLine(ref Vector2 a, ref Vector2 b, Rect rect)
        {
            Vector2 delta = b - a;
            float t0 = 0f;
            float t1 = 1f;
            if (!Clip(-delta.x, a.x - rect.xMin, ref t0, ref t1) ||
                !Clip(delta.x, rect.xMax - a.x, ref t0, ref t1) ||
                !Clip(-delta.y, a.y - rect.yMin, ref t0, ref t1) ||
                !Clip(delta.y, rect.yMax - a.y, ref t0, ref t1))
            {
                return false;
            }

            Vector2 start = a;
            a = start + t0 * delta;
            b = start + t1 * delta;
            return true;
        }

        private static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) < 1e-6f)
            {
                return q >= 0f;
            }

            float t = q / p;
            if (p < 0f)
            {
                if (t > t1) return false;
                if (t > t0) t0 = t;
            }
            else
            {
                if (t < t0) return false;
                if (t < t1) t1 = t;
            }

            return true;
        }

        private static void AddRectOutline(VertexHelper vh, Rect rect, float thickness, Color color)
        {
            AddLine(vh, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin), thickness, color);
            AddLine(vh, new Vector2(rect.xMax, rect.yMin), new Vector2(rect.xMax, rect.yMax), thickness, color);
            AddLine(vh, new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax), thickness, color);
            AddLine(vh, new Vector2(rect.xMin, rect.yMax), new Vector2(rect.xMin, rect.yMin), thickness, color);
        }

        private static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color color)
        {
            Vector2 delta = b - a;
            if (delta.sqrMagnitude < 0.01f)
            {
                return;
            }

            Vector2 normal = new Vector2(-delta.y, delta.x).normalized * (thickness * 0.5f);
            AddQuad(vh, a - normal, b - normal, b + normal, a + normal, color);
        }

        private static void AddCircle(VertexHelper vh, Vector2 center, float radius, Color color, int steps)
        {
            int start = vh.currentVertCount;
            AddVertex(vh, center, color);
            for (int i = 0; i <= steps; i++)
            {
                float angle = i * Mathf.PI * 2f / steps;
                AddVertex(vh, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color);
            }

            for (int i = 0; i < steps; i++)
            {
                vh.AddTriangle(start, start + i + 1, start + i + 2);
            }
        }

        private static void AddTriangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int start = vh.currentVertCount;
            AddVertex(vh, a, color);
            AddVertex(vh, b, color);
            AddVertex(vh, c, color);
            vh.AddTriangle(start, start + 1, start + 2);
        }

        private static void AddQuad(VertexHelper vh, Vector2 min, Vector2 max, Color color)
        {
            AddQuad(vh, new Vector2(min.x, min.y), new Vector2(max.x, min.y),
                new Vector2(max.x, max.y), new Vector2(min.x, max.y), color);
        }

        private static void AddQuad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            int start = vh.currentVertCount;
            AddVertex(vh, a, color);
            AddVertex(vh, b, color);
            AddVertex(vh, c, color);
            AddVertex(vh, d, color);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        private static void AddVertex(VertexHelper vh, Vector2 point, Color color)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.position = point;
            vertex.color = color;
            vh.AddVert(vertex);
        }
    }
}
