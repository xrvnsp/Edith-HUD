using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using Joint = UnityEngine.XR.Hands.XRHandJointID;

namespace SuryaMR
{
    // One instance per hand. The shot stays anchored where it landed as the wrist moves.
    sealed class WebShooter
    {
        const float Range = 4f, Speed = 22f, Life = 1.1f, Hold = 0.08f;
        const int Steps = 32, Spokes = 8;
        static readonly Color Ice = new Color(0.44f, 0.87f, 1f);
        const float PortHeight = 0.029f, PortRadius = 0.009f;
        readonly HandSide handedness;
        static readonly Joint[] Knuckles = { Joint.ThumbProximal, Joint.IndexProximal, Joint.MiddleProximal, Joint.RingProximal, Joint.LittleProximal };
        static readonly Joint[] Tips = { Joint.ThumbTip, Joint.IndexTip, Joint.MiddleTip, Joint.RingTip, Joint.LittleTip };
        static readonly Joint[] Bends = { Joint.ThumbDistal, Joint.IndexIntermediate, Joint.MiddleIntermediate, Joint.RingIntermediate, Joint.LittleIntermediate };
        readonly Dictionary<Joint, Transform> bones = new Dictionary<Joint, Transform>();
        readonly LineRenderer[] strands = new LineRenderer[3], fan = new LineRenderer[Spokes + 3];
        readonly Transform root, shot, impact;
        readonly LineRenderer port, pulse;
        readonly Material fabric;
        readonly Material look;
        float held, released, age = Life;
        bool latched;
        const float StillResponse = 19f, SweepResponse = 48f;
        const float StillDegrees = 0.35f, SweepDegrees = 7f;
        bool hasSight;
        Vector3 sightPoint, sightNormal, steadyAim;
        static readonly Color Gold = new Color(1f, 0.57f, 0.11f);
        static readonly int Power = Shader.PropertyToID("_Power");
        readonly MaterialPropertyBlock energy = new MaterialPropertyBlock();
        SkinnedMeshRenderer glove;
        readonly LineRenderer sight, dot;
        Vector3 aim, launch, target, across, up, previousNozzle, lag;
        float flight, distance;

        public WebShooter(Transform parent, Material material, Material glove, HandSide side)
        {
            look = material;
            fabric = glove;
            handedness = side;
            root = Child(parent, "Web glove");
            shot = Child(root, "Silk");
            impact = Child(shot, "Web");
            port = Line(root, Steps + 1, 0.006f, Ice);
            sight = Line(root, Steps + 1, 0.008f, Gold);
            dot = Line(root, 2, 0.01f, Ice);
            dot.numCapVertices = 4;
            pulse = Line(root, 2, 0.012f, Color.white);
            for (int i = 0; i < strands.Length; i++) strands[i] = Line(shot, Steps + 1, i == 0 ? 0.016f : 0.009f, Ice);
            for (int i = 0; i < fan.Length; i++) fan[i] = Line(impact, i < Spokes ? 2 : Steps + 1, 0.013f, Ice);
            Hide();
        }

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        LineRenderer Line(Transform parent, int count, float width, Color color)
        {
            var line = Child(parent, "Thread").gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial = look;
            line.useWorldSpace = true;
            line.alignment = LineAlignment.View;
            line.positionCount = count;
            line.widthMultiplier = width;
            line.startColor = line.endColor = color;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        public void Hide()
        {
            latched = false;
            LoseTracking();
        }

        public void LoseTracking()
        {
            // A brief loss of tracking is not a release of the firing gesture.
            root.gameObject.SetActive(false);
            shot.gameObject.SetActive(false);
            held = released = 0f;
            age = Life;
            aim = lag = Vector3.zero;
            hasSight = false;
        }

        bool Bind(Transform model)
        {
            if (model == null || !model.TryGetComponent(out XRHandSkeletonDriver driver)) return false;
            bones.Clear();
            foreach (var reference in driver.jointTransformReferences)
                if (reference.jointTransform != null) bones[reference.xrHandJointID] = reference.jointTransform;
            for (int i = 0; i < 5; i++)
                if (!bones.ContainsKey(Knuckles[i]) || !bones.ContainsKey(Bends[i]) || !bones.ContainsKey(Tips[i])) return false;
            if (!bones.ContainsKey(Joint.Wrist)) return false;
            var skin = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin == null || skin.sharedMesh == null) return false;
            // Share the live rig, leaving the menu's hand materials untouched.
            glove = Child(root, "Woven glove").gameObject.AddComponent<SkinnedMeshRenderer>();
            glove.sharedMesh = skin.sharedMesh;
            glove.bones = skin.bones;
            glove.rootBone = skin.rootBone;
            glove.localBounds = skin.localBounds;
            glove.updateWhenOffscreen = true;
            glove.sharedMaterial = fabric;
            glove.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glove.receiveShadows = false;
            return true;
        }

        bool bound;
        public bool Tick(Transform model, float dt)
        {
            if (!bound && !(bound = Bind(model))) return false;
            Vector3 wrist = bones[Joint.Wrist].position;
            Vector3 forward = bones[Joint.MiddleProximal].position - wrist;
            Vector3 side = bones[Joint.IndexProximal].position - bones[Joint.LittleProximal].position;
            Vector3 normal = Vector3.Cross(forward, side).normalized;
            if (forward.magnitude < 0.035f || normal.sqrMagnitude < 0.5f) { LoseTracking(); return false; }
            root.gameObject.SetActive(true);
            Vector3 palm = wrist + forward * 0.55f;
            side = Vector3.Cross(normal, forward).normalized;
            int extended = 0, curled = 0;
            for (int i = 0; i < 5; i++)
            {
                Vector3 knuckle = bones[Knuckles[i]].position, bend = bones[Bends[i]].position, tip = bones[Tips[i]].position;
                float straight = Vector3.Dot((bend - knuckle).normalized, (tip - bend).normalized);
                float reach = Vector3.Distance(tip, palm) / forward.magnitude;
                if (i == 0)
                {
                    // The thumb must point out to the side, not lie across the closed fingers.
                    if (Vector3.Dot(tip - palm, side) > forward.magnitude * 0.45f && straight > 0.15f)
                        extended |= 1;
                }
                else if (straight > 0.38f && reach > 0.81f) extended |= 1 << i;
                else if (straight < 0.32f && reach < 1.02f) curled |= 1 << i;
            }
            Vector3 palmNormal = handedness == HandSide.Right ? normal : -normal;
            Vector3 along = forward.normalized;
            Vector3 nozzle = wrist + palmNormal * PortHeight;
            for (int i = 0; i <= Steps; i++)
            {
                float a = i * 2f * Mathf.PI / Steps;
                port.SetPosition(i, nozzle + PortRadius * (side * Mathf.Cos(a) + along * Mathf.Sin(a)));
            }

            if (aim == Vector3.zero) previousNozzle = nozzle;
            lag = Vector3.ClampMagnitude((lag + previousNozzle - nozzle) * Mathf.Exp(-10f * dt), 0.18f);
            previousNozzle = nozzle;

            bool pointing = (extended & 2) != 0;
            bool signing = extended == 0b10011 && curled == 0b01100;
            bool fire = Trigger(signing, dt);
            bool preview = pointing && !latched;
            sight.enabled = dot.enabled = preview;
            if (preview || fire)
            {
                // Lock the displayed point through the brief squeeze, including small wrist movements.
                if (!signing || !hasSight) UpdateSight(nozzle, dt);
                Vector3 point = sightPoint;
                Vector3 surface = sightNormal;
                Vector3 right = Vector3.Cross(surface, Mathf.Abs(surface.y) > 0.97f ? Vector3.forward : Vector3.up).normalized;
                Vector3 vertical = Vector3.Cross(right, surface);
                float range = Vector3.Distance(nozzle, point);
                if (preview)
                {
                    for (int i = 0; i <= Steps; i++)
                    {
                        float a = i * 2f * Mathf.PI / Steps;
                        sight.SetPosition(i, point + range * 0.009f * (right * Mathf.Cos(a) + vertical * Mathf.Sin(a)));
                    }
                    sight.widthMultiplier = range * 0.0024f;
                    dot.widthMultiplier = range * 0.004f;
                    dot.SetPosition(0, point - right * range * 0.0005f);
                    dot.SetPosition(1, point + right * range * 0.0005f);
                    sight.startColor = sight.endColor = signing ? Ice : Gold;
                }
                if (fire)
                {
                    launch = nozzle;
                    target = point;
                    across = right;
                    up = vertical;
                    distance = range;
                    flight = distance / Speed;
                    age = 0f;
                    shot.gameObject.SetActive(true);
                }
            }
            if (!preview) hasSight = false;
            float flash = Mathf.Clamp01(1f - age / 0.18f);
            float charge = Mathf.Max(flash, !latched ? Mathf.Clamp01(held / Hold) : 0f);
            energy.SetFloat(Power, charge);
            glove.SetPropertyBlock(energy);
            port.startColor = port.endColor = Color.Lerp(Gold, Ice, charge);
            port.widthMultiplier = 0.006f + 0.008f * charge;
            pulse.SetPosition(0, nozzle);
            pulse.SetPosition(1, nozzle + palmNormal * (0.003f + 0.015f * flash));
            pulse.widthMultiplier = 0.012f + 0.025f * flash;
            if (age < Life) DrawShot(nozzle, dt);
            return fire;
        }

        void UpdateSight(Vector3 nozzle, float dt)
        {
            // Project the finger ray onto the range sphere, then aim the wrist at that point.
            Vector3 knuckle = bones[Joint.IndexProximal].position;
            Vector3 finger = (bones[Joint.IndexTip].position - knuckle).normalized;
            Vector3 offset = knuckle - nozzle;
            float along = Vector3.Dot(offset, finger);
            float travel = Mathf.Sqrt(Mathf.Max(0f, Range * Range - offset.sqrMagnitude + along * along)) - along;
            Vector3 desired = (offset + finger * travel).normalized;
            // Measure tremor against the last accepted input, not the still-moving sight.
            if (!hasSight) aim = steadyAim = desired;
            if (Vector3.Angle(steadyAim, desired) > StillDegrees) steadyAim = desired;
            float error = Vector3.Angle(aim, steadyAim);
            if (error < 0.12f) aim = steadyAim;
            else
            {
                float speed = Mathf.Lerp(StillResponse, SweepResponse, Mathf.InverseLerp(StillDegrees, SweepDegrees, error));
                aim = Vector3.Slerp(aim, steadyAim, 1f - Mathf.Exp(-speed * dt)).normalized;
            }
            sightPoint = nozzle + aim * Range;
            sightNormal = -aim;
            if (Physics.Raycast(nozzle, aim, out RaycastHit hit, Range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && hit.distance > 0.15f)
            {
                sightNormal = hit.normal;
                sightPoint = hit.point + hit.normal * 0.006f;
            }
            hasSight = true;
        }

        bool Trigger(bool gesture, float dt)
        {
            held = gesture ? held + dt : 0f;
            released = gesture ? 0f : released + dt;
            if (released >= 0.12f) latched = false;
            if (latched || held < Hold || age < 0.32f) return false;
            latched = true;
            return true;
        }

        void DrawShot(Vector3 nozzle, float dt)
        {
            age += dt;
            if (age >= Life) { shot.gameObject.SetActive(false); return; }
            float reach = Mathf.Clamp01(age / flight);
            float after = Mathf.Max(0f, age - flight);
            float slack = Mathf.Clamp(distance - Vector3.Distance(nozzle, target), 0f, 0.6f);
            float sag = Mathf.Min(0.28f, 0.022f * distance + slack * 0.44f) * reach;
            float snap = Mathf.Exp(-13f * after) * Mathf.Sin(38f * after);
            float fade = Mathf.Clamp01((Life - age) / 0.32f);
            // The tip flies independently. Compensate for gravity to hit the sight.
            Vector3 end = Vector3.Lerp(launch, target, reach) + Vector3.up * (4.905f * flight * flight * reach * (1f - reach));
            for (int j = 0; j < strands.Length; j++)
            {
                var line = strands[j];
                line.startColor = line.endColor = new Color(0.65f, 0.9f, 1f, fade);
                for (int i = 0; i <= Steps; i++)
                {
                    float t = (float)i / Steps;
                    float bow = 4f * t * (1f - t);
                    float a = t * 22f + j * 2.094f - 9f * Mathf.Min(age, flight);
                    float radius = bow * (0.004f + 0.045f * (1f - reach) + 0.012f * snap);
                    Vector3 center = Vector3.Lerp(nozzle, end, t) + bow *
                        (Vector3.down * sag * (1f - snap) + lag * (1f - t) * 1.6f);
                    line.SetPosition(i, center + radius * (across * Mathf.Cos(a) + up * Mathf.Sin(a)));
                }
            }
            impact.gameObject.SetActive(reach >= 1f);
            if (reach < 1f) return;
            float size = Mathf.Min(0.38f, distance * 0.16f) * Mathf.SmoothStep(0f, 1f, after / 0.09f) * (1f + 0.13f * snap);
            for (int j = 0; j < fan.Length; j++)
            {
                var line = fan[j];
                line.startColor = line.endColor = new Color(Ice.r, Ice.g, Ice.b, fade);
                for (int i = 0; i < line.positionCount; i++)
                {
                    float a = 2f * Mathf.PI * (j < Spokes ? (float)j / Spokes : (float)i / Steps);
                    float r = j < Spokes ? i : (j - Spokes + 1) * (0.29f + 0.04f * Mathf.Cos(Spokes * a));
                    r *= 1f + 0.09f * Mathf.Sin(3f * a) + 0.06f * Mathf.Cos(5f * a);
                    line.SetPosition(i, target + size * r * (across * Mathf.Cos(a) + up * Mathf.Sin(a)));
                }
            }
        }
    }
}
