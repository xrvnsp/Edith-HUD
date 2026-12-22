using System.Collections.Generic;
using UnityEngine;

namespace SuryaMR
{
    sealed class CastingTrail
    {
        readonly TrailRenderer trail;
        readonly List<(Vector3 point, float time)> samples = new List<(Vector3, float)>(128);
        const float Duration = 2.5f, Diameter = 0.12f;

        public CastingTrail(Transform parent, Material glow)
        {
            trail = new GameObject("Casting trail").AddComponent<TrailRenderer>();
            trail.transform.SetParent(parent, false);
            trail.sharedMaterial = glow;
            trail.emitting = false;
            trail.time = 0.65f;
            trail.minVertexDistance = 0.003f;
            trail.startWidth = 0.016f;
            trail.endWidth = 0f;
            trail.startColor = new Color(1f, 0.84f, 0.5f);
            trail.endColor = new Color(1f, 0.52f, 0.12f, 0f);
            trail.numCapVertices = 4;
            trail.numCornerVertices = 3;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
        }

        public void Clear()
        {
            samples.Clear();
            trail.emitting = false;
            trail.Clear();
        }

        public bool Trace(Vector3 point, Quaternion facing)
        {
            while (samples.Count > 0 && Time.time - samples[0].time > Duration) samples.RemoveAt(0);
            if (samples.Count > 0)
            {
                float step = Vector3.Distance(samples[samples.Count - 1].point, point);
                if (step > 0.15f) Clear();
                else if (step < 0.009f) return false;
            }
            trail.transform.position = point;
            trail.emitting = true;
            samples.Add((point, Time.time));
            // Look backwards so reaching out before drawing doesn't count against the loop.
            Quaternion inverse = Quaternion.Inverse(facing);
            Vector2 previous = Vector2.zero, min = Vector2.zero, max = Vector2.zero;
            float length = 0f, twiceArea = 0f;
            for (int i = samples.Count - 2; i >= 0; i--)
            {
                Vector2 p = inverse * (samples[i].point - point);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
                length += Vector2.Distance(p, previous);
                twiceArea += previous.x * p.y - previous.y * p.x;
                previous = p;
                Vector2 size = max - min;
                float d = Mathf.Min(size.x, size.y);
                if (d < Diameter || d < 0.62f * Mathf.Max(size.x, size.y) || p.magnitude > d * 0.32f) continue;
                float perimeter = length + p.magnitude;
                // A circle maximises enclosed area for a given length.
                if (2f * Mathf.PI * Mathf.Abs(twiceArea) > 0.65f * perimeter * perimeter) return true;
            }
            return false;
        }
    }
}
