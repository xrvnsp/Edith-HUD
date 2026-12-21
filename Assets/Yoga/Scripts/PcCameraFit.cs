using System.Collections.Generic;
using UnityEngine;

namespace SuryaMR
{
    /// <summary>
    /// Works out where the glasses' camera sits and how wide it sees, from points whose place is known both in 3D
    /// (relative to the head) and on the camera's picture. A pinhole camera fitted by Levenberg-Marquardt.
    /// </summary>
    public static class PcCameraFit
    {
        public struct Model
        {
            public Vector3 position;    // from the head, metres
            public Vector3 euler;       // from the head, degrees
            public float fov;           // vertical, degrees
        }

        public struct Sample
        {
            public Vector3 point;       // head space, metres
            public Vector2 uv;          // on the camera's picture, 0..1 from the bottom left
        }

        // How far each value is trusted to be from its starting point, and how exact a click is.
        private const float ClickError = 0.01f;     // of the picture's height
        private const float PositionSpread = 0.03f; // metres
        private const float AngleSpread = 20f;      // degrees
        private const float FovSpread = 15f;        // degrees
        private const int Unknowns = 7;

        public static Vector2 Project(Model model, Vector3 point, float aspect)
        {
            Vector3 seen = Quaternion.Inverse(Quaternion.Euler(model.euler)) * (point - model.position);
            float depth = Mathf.Max(seen.z, 0.01f);
            float focal = 0.5f / Mathf.Tan(model.fov * 0.5f * Mathf.Deg2Rad);
            return new Vector2(0.5f + focal / aspect * seen.x / depth, 0.5f + focal * seen.y / depth);
        }

        /// <summary>Typical distance between where the points are drawn and where they were clicked, as a part of
        /// the picture's height.</summary>
        public static float Error(Model model, IReadOnlyList<Sample> samples, float aspect)
        {
            if (samples.Count == 0) return 0f;
            float sum = 0f;
            foreach (var sample in samples)
            {
                Vector2 off = Project(model, sample.point, aspect) - sample.uv;
                off.x *= aspect;
                sum += off.sqrMagnitude;
            }
            return Mathf.Sqrt(sum / samples.Count);
        }

        public static Model Solve(Model start, IReadOnlyList<Sample> samples, float aspect)
        {
            var x = new double[Unknowns]
            {
                start.position.x, start.position.y, start.position.z,
                start.euler.x, start.euler.y, start.euler.z, start.fov
            };
            var steps = new double[] { 1e-3, 1e-3, 1e-3, 0.05, 0.05, 0.05, 0.05 };
            double damping = 1e-2;
            double[] residuals = Residuals(x, start, samples, aspect);
            double cost = Sum(residuals);

            for (int iteration = 0; iteration < 80; iteration++)
            {
                var jacobian = new double[residuals.Length, Unknowns];
                for (int k = 0; k < Unknowns; k++)
                {
                    var moved = (double[])x.Clone();
                    moved[k] += steps[k];
                    double[] after = Residuals(moved, start, samples, aspect);
                    for (int i = 0; i < residuals.Length; i++) jacobian[i, k] = (after[i] - residuals[i]) / steps[k];
                }

                var a = new double[Unknowns, Unknowns];
                var b = new double[Unknowns];
                for (int r = 0; r < Unknowns; r++)
                {
                    for (int c = 0; c < Unknowns; c++)
                        for (int i = 0; i < residuals.Length; i++) a[r, c] += jacobian[i, r] * jacobian[i, c];
                    for (int i = 0; i < residuals.Length; i++) b[r] -= jacobian[i, r] * residuals[i];
                    a[r, r] *= 1 + damping;
                }

                double[] change = SolveLinear(a, b);
                if (change == null) break;
                var next = new double[Unknowns];
                for (int k = 0; k < Unknowns; k++) next[k] = x[k] + change[k];
                double[] nextResiduals = Residuals(next, start, samples, aspect);
                double nextCost = Sum(nextResiduals);
                if (nextCost < cost)
                {
                    bool settled = cost - nextCost < 1e-8;
                    x = next;
                    residuals = nextResiduals;
                    cost = nextCost;
                    damping *= 0.3;
                    if (settled) break;
                }
                else damping *= 8;
            }
            return ToModel(x, start);
        }

        // A camera on the glasses cannot be far from where it started; wrong clicks must not move it there.
        private static Model ToModel(double[] x, Model start)
        {
            float Within(double value, float centre, float limit) => Mathf.Clamp((float)value, centre - limit, centre + limit);
            return new Model
            {
                position = new Vector3(Within(x[0], 0f, 0.08f), Within(x[1], 0f, 0.08f), Within(x[2], 0f, 0.08f)),
                euler = new Vector3(Within(x[3], start.euler.x, 25f), Within(x[4], start.euler.y, 25f),
                    Within(x[5], start.euler.z, 25f)),
                fov = Within(x[6], start.fov, 20f)
            };
        }

        // Two numbers for each clicked point, then one for each value's distance from where it started.
        private static double[] Residuals(double[] x, Model start, IReadOnlyList<Sample> samples, float aspect)
        {
            Model model = ToModel(x, start);
            var residuals = new double[samples.Count * 2 + Unknowns];
            for (int i = 0; i < samples.Count; i++)
            {
                Vector2 off = Project(model, samples[i].point, aspect) - samples[i].uv;
                residuals[i * 2] = off.x * aspect / ClickError;
                residuals[i * 2 + 1] = off.y / ClickError;
            }
            int at = samples.Count * 2;
            residuals[at] = x[0] / PositionSpread;
            residuals[at + 1] = x[1] / PositionSpread;
            residuals[at + 2] = x[2] / PositionSpread;
            residuals[at + 3] = (x[3] - start.euler.x) / AngleSpread;
            residuals[at + 4] = (x[4] - start.euler.y) / AngleSpread;
            residuals[at + 5] = (x[5] - start.euler.z) / AngleSpread;
            residuals[at + 6] = (x[6] - start.fov) / FovSpread;
            return residuals;
        }

        private static double Sum(double[] residuals)
        {
            double sum = 0;
            foreach (double r in residuals) sum += r * r;
            return sum;
        }

        // Gaussian elimination with partial pivoting. Null when the system cannot be solved.
        private static double[] SolveLinear(double[,] a, double[] b)
        {
            int n = b.Length;
            for (int column = 0; column < n; column++)
            {
                int pivot = column;
                for (int row = column + 1; row < n; row++)
                    if (System.Math.Abs(a[row, column]) > System.Math.Abs(a[pivot, column])) pivot = row;
                if (System.Math.Abs(a[pivot, column]) < 1e-12) return null;
                if (pivot != column)
                {
                    for (int c = 0; c < n; c++) (a[column, c], a[pivot, c]) = (a[pivot, c], a[column, c]);
                    (b[column], b[pivot]) = (b[pivot], b[column]);
                }
                for (int row = column + 1; row < n; row++)
                {
                    double factor = a[row, column] / a[column, column];
                    for (int c = column; c < n; c++) a[row, c] -= factor * a[column, c];
                    b[row] -= factor * b[column];
                }
            }
            var result = new double[n];
            for (int row = n - 1; row >= 0; row--)
            {
                double value = b[row];
                for (int c = row + 1; c < n; c++) value -= a[row, c] * result[c];
                result[row] = value / a[row, row];
            }
            return result;
        }
    }
}
