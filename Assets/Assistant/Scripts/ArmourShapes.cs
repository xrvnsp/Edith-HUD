using System;
using System.Collections.Generic;
using UnityEngine;

namespace SuryaMR
{
    /// <summary>
    /// Smooth shapes for the gauntlets. Neighbouring faces share their corners, so light runs across them without
    /// facets, and every corner carries a shade that darkens grooves and overlaps.
    /// </summary>
    internal static class ArmourShapes
    {
        const int Sides = 40;

        /// <summary>One cross-section of a turned shape: where along Z, half width, half height, and shade.</summary>
        public readonly struct Ring
        {
            public readonly float z, x, y, shade;
            public Ring(float z, float x, float y, float shade = 1f) { this.z = z; this.x = x; this.y = y; this.shade = shade; }
        }

        /// <summary>A shape turned about Z. Angles run from +X toward +Y; less than a full turn leaves a half shell.</summary>
        public static Mesh Turned(IReadOnlyList<Ring> rings, float from = 0f, float to = 360f)
        {
            bool whole = to - from >= 359.9f;
            int columns = whole ? Sides : Mathf.Max(8, Mathf.RoundToInt(Sides * (to - from) / 360f)) + 1;
            return Grid(columns, rings.Count, whole, (i, j) =>
            {
                float angle = (from + (to - from) * i / (whole ? columns : columns - 1f)) * Mathf.Deg2Rad;
                var ring = rings[j];
                return (new Vector3(Mathf.Cos(angle) * ring.x, Mathf.Sin(angle) * ring.y, ring.z), ring.shade);
            }, false);
        }

        /// <summary>An egg shape with the given half sizes.</summary>
        public static Mesh Dome(float x, float y, float z)
        {
            var rings = new Ring[18];
            for (int i = 0; i < rings.Length; i++)
            {
                float t = Mathf.PI * i / (rings.Length - 1);
                rings[i] = new Ring(-Mathf.Cos(t) * z, Mathf.Sin(t) * x, Mathf.Sin(t) * y);
            }
            return Turned(rings);
        }

        /// <summary>A ring of round wire in the XY plane.</summary>
        public static Mesh Torus(float radius, float wire)
        {
            const int round = 14;
            return Grid(Sides, round + 1, true, (i, j) =>
            {
                float a = i * Mathf.PI * 2f / Sides, b = j * Mathf.PI * 2f / round;
                float out_ = radius + wire * Mathf.Cos(b);
                return (new Vector3(Mathf.Cos(a) * out_, Mathf.Sin(a) * out_, wire * Mathf.Sin(b)), 1f);
            }, false);
        }

        /// <summary>A round bead along a line, for trims and panel seams.</summary>
        public static Mesh Bead(IReadOnlyList<Vector3> path, float radius, float shade = 1f)
        {
            const int round = 10;
            return Grid(round, path.Count, true, (i, j) =>
            {
                Vector3 tangent = (path[Mathf.Min(j + 1, path.Count - 1)] - path[Mathf.Max(j - 1, 0)]).normalized;
                Vector3 side = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 other = Vector3.Cross(tangent, side);
                float a = i * Mathf.PI * 2f / round;
                // Thinner at the two ends, so the bead does not stop as an open pipe.
                float thin = j == 0 || j == path.Count - 1 ? 0.15f : 1f;
                return (path[j] + (side * Mathf.Cos(a) + other * Mathf.Sin(a)) * (radius * thin), shade);
            }, false);
        }

        /// <summary>A curved sheet. point(u, v) runs over 0..1 both ways; its face looks toward outward.</summary>
        public static Mesh Sheet(int across, int along, Func<float, float, Vector3> point, Vector3 outward,
            Func<float, float, float> shade)
        {
            Vector3 du = point(0.6f, 0.5f) - point(0.4f, 0.5f), dv = point(0.5f, 0.6f) - point(0.5f, 0.4f);
            bool flip = Vector3.Dot(Vector3.Cross(du, dv), outward) < 0f;
            return Grid(across, along, false, (i, j) =>
            {
                float u = i / (across - 1f), v = j / (along - 1f);
                return (point(u, v), shade(u, v));
            }, flip);
        }

        static Mesh Grid(int columns, int rows, bool wraps, Func<int, int, (Vector3 point, float shade)> at, bool flip)
        {
            var vertices = new Vector3[columns * rows];
            var colours = new Color[columns * rows];
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < columns; i++)
                {
                    var (point, shade) = at(i, j);
                    vertices[j * columns + i] = point;
                    colours[j * columns + i] = new Color(shade, shade, shade, 1f);
                }

            var triangles = new List<int>();
            for (int j = 0; j + 1 < rows; j++)
                for (int i = 0; i < (wraps ? columns : columns - 1); i++)
                {
                    int a = j * columns + i, b = j * columns + (i + 1) % columns, c = a + columns, d = b + columns;
                    if (flip) triangles.AddRange(new[] { a, c, b, b, c, d });
                    else triangles.AddRange(new[] { a, b, c, b, d, c });
                }

            var mesh = new Mesh { vertices = vertices, colors = colours, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
