using System.Collections.Generic;
using UnityEngine;

namespace ArTable.Viewer
{
    /// <summary>2D polygon tests, e.g. whether a point on a detected plane lies inside its boundary.</summary>
    public static class Polygon2D
    {
        /// <summary>
        /// True if <paramref name="point"/> is inside the polygon (even-odd rule, so the winding order does
        /// not matter). Fewer than three points is never a polygon.
        /// </summary>
        public static bool Contains(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3) return false;
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[i], b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }
    }
}
