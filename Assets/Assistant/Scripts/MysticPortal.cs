using System;
using System.Collections.Generic;
using UnityEngine;

namespace SuryaMR
{
    /// <summary>
    /// The mystic experience: a round gateway that opens in front of the wearer with spinning rings of fire around it and
    /// another sky inside (a nebula, a folded "multiverse", a twin-sun dawn). While it is open, a small circle of the same
    /// kind turns behind each open palm that faces away from the wearer. Everything is drawn in code, and the designs
    /// are made up here: ordinary circles, gears and stars, not copied from any film.
    /// </summary>
    public sealed class MysticPortal : MonoBehaviour
    {
        public const float Radius = 0.3f;
        const float SecondsPerWorld = 18f, BlendSeconds = 1.6f, OpenSeconds = 1.3f;
        static readonly Color Fire = new Color(1f, 0.52f, 0.12f, 1f);
        static readonly Color Hot = new Color(1f, 0.84f, 0.5f, 1f);
        static readonly string[] Names = { "NEBULA", "MULTIVERSE", "TWIN DAWN" };

        TrackedHandPoseProvider hands;
        Transform head;
        Material disc, lineLook, haloLook, flareLook;
        AudioSource voice;
        AudioClip openClip, switchClip, closeClip;

        Transform portal;
        Transform halo;
        LineRenderer rim, rimInner;
        ParticleSystem sparks;
        readonly List<(Transform turn, float speed)> spins = new List<(Transform, float)>();
        readonly List<(LineRenderer line, Color colour)> rings = new List<(LineRenderer, Color)>();
        readonly Mandala[] circles = new Mandala[2];

        bool wanted, visible = true;
        float open, clock, sinceSwitch;
        int world;
        readonly float[] mix = new float[3] { 1f, 0f, 0f };

        sealed class Mandala
        {
            public Transform root, glow;
            public Material glowLook;
            public readonly List<(Transform turn, float speed)> spins = new List<(Transform, float)>();
            public float shown;
            public Quaternion facing = Quaternion.identity;
            public Vector3 position;
        }

        /// <summary>True from the moment it starts opening until it has finished closing.</summary>
        public bool IsOpen => wanted || open > 0f;
        public string WorldName => Names[world];

        /// <summary>Lets the finale hide the gateway while the screen is white.</summary>
        public bool Visible
        {
            get => visible;
            set { visible = value; if (portal != null) portal.gameObject.SetActive(value && open > 0f); }
        }

        public void Init(TrackedHandPoseProvider handProvider, Transform headTransform)
        {
            hands = handProvider;
            head = headTransform;

            lineLook = Glow.Material(Texture2D.whiteTexture);
            lineLook.SetColor("_Tint", new Color(1.1f, 1.1f, 1.1f, 1f));
            flareLook = Glow.Material(Glow.Soft);
            haloLook = Glow.Material(Glow.Soft);
            var shader = Resources.Load<Shader>("AssistantPortal");
            if (shader == null) Debug.LogError("[MysticPortal] The portal shader is missing from Resources.");
            disc = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));

            voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0f;
            openClip = Clip("Portal opens", 1.7f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * (60f * t + 70f * t * t)) * 0.5f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 1.7f)) +
                n * 0.22f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 1.4f)), 2f) +
                (Mathf.Sin(2f * Mathf.PI * 1046f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 1568f * t) + 0.4f * Mathf.Sin(2f * Mathf.PI * 2093f * t)) *
                0.07f * Mathf.Clamp01((t - 0.5f) * 3f) * Mathf.Exp(-(t - 0.5f) * 2.2f));
            switchClip = Clip("Portal turns", 0.7f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * (300f * t + 900f * t * t)) * 0.25f * Mathf.Exp(-t * 4f) +
                n * 0.15f * Mathf.Exp(-t * 9f) + Mathf.Sin(2f * Mathf.PI * 1568f * t) * 0.1f * Mathf.Exp(-t * 5f));
            closeClip = Clip("Portal closes", 0.9f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * (180f * t - 150f * t * t)) * 0.5f * Mathf.Exp(-t * 3f) + n * 0.2f * Mathf.Exp(-t * 6f));

            BuildPortal();
            BuildPalmCircles();
            portal.gameObject.SetActive(false);
        }

        /// <summary>Opens the gateway with its centre at a point, facing the way the rotation's forward points away from the wearer.</summary>
        public void Open(Vector3 centre, Quaternion rotation)
        {
            portal.SetPositionAndRotation(centre, rotation);
            if (!wanted) voice.PlayOneShot(openClip, 0.8f);
            wanted = true;
            sinceSwitch = 0f;
            portal.gameObject.SetActive(visible);
        }

        public void ResetCasting()
        {
            wanted = false;
            open = 0f;
            voice.Stop();
            sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            portal.gameObject.SetActive(false);
            foreach (var circle in circles)
            {
                circle.shown = 0f;
                circle.root.gameObject.SetActive(false);
            }
        }

        public void Close()
        {
            if (!wanted) return;
            wanted = false;
            voice.PlayOneShot(closeClip, 0.7f);
        }

        public void NextWorld()
        {
            world = (world + 1) % Names.Length;
            sinceSwitch = 0f;
            voice.PlayOneShot(switchClip, 0.8f);
        }

        void Update() => Advance(Time.deltaTime);

        /// <summary>Moves everything on by a time step. Update does this; it is open to being called for stills.</summary>
        public void Advance(float dt)
        {
            clock += dt;
            sinceSwitch += dt;
            if (wanted && sinceSwitch > SecondsPerWorld) NextWorld();

            open = Mathf.MoveTowards(open, wanted ? 1f : 0f, dt / OpenSeconds);
            for (int i = 0; i < mix.Length; i++) mix[i] = Mathf.MoveTowards(mix[i], i == world ? 1f : 0f, dt / BlendSeconds);

            float eased = Mathf.SmoothStep(0f, 1f, open);
            if (portal != null)
            {
                if (open <= 0f && portal.gameObject.activeSelf) portal.gameObject.SetActive(false);
                if (open > 0f) Show(eased, dt);
            }
            UpdatePalmCircles(dt);
        }

        // ------------------------------------------------------------------ the gateway

        void Show(float eased, float dt)
        {
            disc.SetVector("_Mix", new Vector4(mix[0], mix[1], mix[2], 0f));
            disc.SetFloat("_Open", eased);
            disc.SetFloat("_Clock", clock);

            foreach (var (turn, speed) in spins) turn.Rotate(0f, 0f, speed * dt, Space.Self);
            float fade = Mathf.Clamp01((eased - 0.15f) / 0.6f);
            foreach (var (line, colour) in rings)
                line.startColor = line.endColor = new Color(colour.r, colour.g, colour.b, colour.a * fade);

            float radius = Radius * eased;
            Crackle(rim, radius, 0.012f, 0f);
            Crackle(rimInner, radius * 0.985f, 0.02f, 2.1f);
            rim.startColor = rim.endColor = new Color(Fire.r, Fire.g, Fire.b, Mathf.Clamp01(eased * 3f));
            rimInner.startColor = rimInner.endColor = new Color(Hot.r, Hot.g, Hot.b, Mathf.Clamp01(eased * 3f));

            haloLook.SetColor("_Tint", new Color(1f, 0.45f, 0.1f, 0.4f * eased));
            halo.localScale = Vector3.one * (2f * Radius * 2.2f);

            var shape = sparks.shape;
            shape.radius = Mathf.Max(0.01f, radius);
            var emission = sparks.emission;
            emission.rateOverTime = 170f * eased;
            if (!sparks.isPlaying) sparks.Play();
        }

        void Crackle(LineRenderer line, float radius, float wobble, float phase)
        {
            const int steps = 132;
            line.positionCount = steps;
            for (int i = 0; i < steps; i++)
            {
                float a = i * 2f * Mathf.PI / steps;
                float r = radius * (1f + wobble * (Mathf.Sin(a * 9f + clock * 7f + phase) * 0.6f + Mathf.Sin(a * 17f - clock * 11f + phase * 2f) * 0.4f));
                line.SetPosition(i, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
            }
        }

        void BuildPortal()
        {
            portal = Group("Portal", transform);

            halo = Quad("Halo", portal, haloLook);
            halo.localPosition = new Vector3(0f, 0f, 0.03f);

            var sky = Quad("Sky", portal, disc);
            sky.localScale = Vector3.one * (2f * Radius);

            rim = Line(Group("Rim", portal), 0.012f, Fire, true);
            rimInner = Line(Group("Inner rim", portal), 0.004f, Hot, true);

            // A ring of teeth.
            var gear = Spinner("Gear", portal, 13f);
            var teeth = Line(Group("Teeth", gear), 0.005f, Fire, true);
            const int tooth = 44;
            var points = new List<Vector3>();
            for (int k = 0; k < tooth; k++)
            {
                float a0 = k * 2f * Mathf.PI / tooth, a1 = a0 + Mathf.PI / tooth;
                float inner = Radius * 1.07f, outer = Radius * 1.12f;
                points.Add(Polar(inner, a0)); points.Add(Polar(outer, a0));
                points.Add(Polar(outer, a1)); points.Add(Polar(inner, a1));
            }
            teeth.positionCount = points.Count;
            teeth.SetPositions(points.ToArray());
            Track(teeth, Fire);

            // An eight-pointed band of points around the gateway, with a small circle on each tip.
            var star = Spinner("Star", portal, -8f);
            var lines = Line(Group("Star lines", star), 0.0035f, Hot, true);
            lines.positionCount = 16;
            for (int k = 0; k < 16; k++) lines.SetPosition(k, Polar(Radius * (k % 2 == 0 ? 1.34f : 1.13f), k * Mathf.PI / 8f));
            Track(lines, Hot);
            for (int k = 0; k < 8; k++)
            {
                var small = Line(Group("Seal", star), 0.003f, Fire, true);
                Circle(small, Polar(Radius * 1.34f, k * Mathf.PI / 4f), Radius * 0.045f, 24);
                Track(small, Fire);
            }

            // Heavy arcs, turning the other way.
            var turning = Spinner("Arcs", portal, 21f);
            for (int k = 0; k < 3; k++)
            {
                var arc = Line(Group("Arc", turning), 0.014f, Fire, false);
                const int steps = 28;
                arc.positionCount = steps;
                for (int i = 0; i < steps; i++)
                    arc.SetPosition(i, Polar(Radius * 1.22f, (k * 120f + 50f * i / (steps - 1)) * Mathf.Deg2Rad));
                Track(arc, Fire);
            }
            var outerRing = Line(Group("Outer ring", portal), 0.0025f, Fire, true);
            Circle(outerRing, Vector3.zero, Radius * 1.46f, 96);
            Track(outerRing, new Color(Fire.r, Fire.g, Fire.b, 0.7f));

            sparks = Sparks();
        }

        ParticleSystem Sparks()
        {
            var made = new GameObject("Sparks", typeof(ParticleSystem));
            made.transform.SetParent(portal, false);
            var ps = made.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = 700;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.12f, 0.75f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.005f, 0.015f);
            main.startColor = new ParticleSystem.MinMaxGradient(Hot, Fire);
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = Radius;
            shape.radiusThickness = 0f;
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Hot, 0f), new GradientColorKey(Fire, 0.6f), new GradientColorKey(new Color(0.8f, 0.2f, 0.05f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var shrink = ps.sizeOverLifetime;
            shrink.enabled = true;
            shrink.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.2f)));
            var renderer = made.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = flareLook;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        // ------------------------------------------------------------------ a circle behind each open palm

        void BuildPalmCircles()
        {
            for (int i = 0; i < circles.Length; i++)
            {
                var circle = new Mandala { root = Group(i == 0 ? "Left palm circle" : "Right palm circle", transform) };
                var glowLook = Glow.Material(Glow.Soft);
                glowLook.SetColor("_Tint", new Color(1f, 0.5f, 0.12f, 0.45f));
                circle.glowLook = glowLook;
                circle.glow = Quad("Glow", circle.root, glowLook);
                circle.glow.localScale = Vector3.one * 0.3f;
                circle.glow.localPosition = new Vector3(0f, 0f, 0.01f);

                const float r = 0.1f;
                Circle(Line(Group("Rim", circle.root), 0.003f, Fire, true), Vector3.zero, r, 64);
                Circle(Line(Group("Inner", circle.root), 0.0018f, Hot, true), Vector3.zero, r * 0.42f, 40);

                var gear = Group("Gear", circle.root);
                circle.spins.Add((gear, 40f));
                var teeth = Line(Group("Teeth", gear), 0.0018f, Fire, true);
                var points = new List<Vector3>();
                const int tooth = 28;
                for (int k = 0; k < tooth; k++)
                {
                    float a0 = k * 2f * Mathf.PI / tooth, a1 = a0 + Mathf.PI / tooth;
                    points.Add(Polar(r * 0.86f, a0)); points.Add(Polar(r * 0.94f, a0));
                    points.Add(Polar(r * 0.94f, a1)); points.Add(Polar(r * 0.86f, a1));
                }
                teeth.positionCount = points.Count;
                teeth.SetPositions(points.ToArray());

                var star = Group("Star", circle.root);
                circle.spins.Add((star, -55f));
                var lines = Line(Group("Star lines", star), 0.0022f, Hot, true);
                lines.positionCount = 8;
                for (int k = 0; k < 8; k++) lines.SetPosition(k, Polar(r * 0.78f, (k * 3 % 8) * Mathf.PI / 4f));
                circle.root.gameObject.SetActive(false);
                circles[i] = circle;
            }
        }

        void UpdatePalmCircles(float dt)
        {
            for (int i = 0; i < circles.Length; i++)
            {
                var circle = circles[i];
                if (circle == null) continue;
                bool show = false;
                if (hands != null && wanted && open > 0.6f && PalmFrame((HandSide)i, out Vector3 palm, out Vector3 normal, out Vector3 up) &&
                    Vector3.Dot(normal, (palm - head.position).normalized) > 0.5f)
                {
                    show = true;
                    var target = Quaternion.LookRotation(normal, up);
                    circle.facing = circle.shown <= 0f ? target : Quaternion.Slerp(circle.facing, target, 1f - Mathf.Exp(-14f * dt));
                    circle.position = palm + normal * 0.075f;
                }
                circle.shown = Mathf.MoveTowards(circle.shown, show ? 1f : 0f, dt / 0.25f);
                bool on = circle.shown > 0.001f;
                if (circle.root.gameObject.activeSelf != on) circle.root.gameObject.SetActive(on);
                if (!on) continue;

                float eased = Mathf.SmoothStep(0f, 1f, circle.shown);
                circle.root.SetPositionAndRotation(circle.position, circle.facing);
                circle.root.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, eased);
                circle.glowLook.SetColor("_Tint", new Color(1f, 0.5f, 0.12f, 0.45f * eased));
                foreach (var (turn, speed) in circle.spins) turn.Rotate(0f, 0f, speed * dt, Space.Self);
            }
        }

        // Where the palm is, which way it faces and which way the fingers point. False when the hand is not tracked.
        public bool PalmFrame(HandSide side, out Vector3 palm, out Vector3 normal, out Vector3 up)
        {
            normal = up = default;
            if (!hands.TryGetGrab(side, false, out palm, out _) || !hands.TryGetThumbTip(side, out Vector3 thumb) ||
                !hands.TryGetMiddleTip(side, out Vector3 middle)) return false;
            Vector3 toThumb = thumb - palm;
            up = middle - palm;
            normal = (side == HandSide.Left ? Vector3.Cross(toThumb, up) : Vector3.Cross(up, toThumb)).normalized;
            return normal.sqrMagnitude > 0.5f && up.sqrMagnitude > 1e-6f;
        }

        // ------------------------------------------------------------------ drawing helpers

        static Vector3 Polar(float radius, float angle) => new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);

        static void Circle(LineRenderer line, Vector3 centre, float radius, int steps)
        {
            line.positionCount = steps;
            for (int i = 0; i < steps; i++) line.SetPosition(i, centre + Polar(radius, i * 2f * Mathf.PI / steps));
        }

        void Track(LineRenderer line, Color colour) => rings.Add((line, colour));

        Transform Spinner(string name, Transform parent, float speed)
        {
            var made = Group(name, parent);
            spins.Add((made, speed));
            return made;
        }

        LineRenderer Line(Transform on, float width, Color colour, bool loop)
        {
            var line = on.gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.sharedMaterial = lineLook;
            line.widthMultiplier = width;
            line.startColor = line.endColor = colour;
            line.numCapVertices = 0;
            line.numCornerVertices = 0;
            line.loop = loop;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        static Transform Quad(string name, Transform parent, Material look)
        {
            var made = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            made.transform.SetParent(parent, false);
            made.GetComponent<MeshFilter>().sharedMesh = Glow.Square();
            var renderer = made.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = look;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return made.transform;
        }

        static Transform Group(string name, Transform parent)
        {
            var made = new GameObject(name).transform;
            made.SetParent(parent, false);
            return made;
        }

        static AudioClip Clip(string name, float seconds, Func<float, float, float> wave)
        {
            const int rate = 44100;
            var samples = new float[Mathf.CeilToInt(seconds * rate)];
            var random = new System.Random(23);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = Mathf.Clamp(wave((float)i / rate, (float)random.NextDouble() * 2f - 1f), -1f, 1f);
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        void OnDestroy()
        {
            if (disc != null) Destroy(disc);
            if (lineLook != null) Destroy(lineLook);
            if (haloLook != null) Destroy(haloLook);
            if (flareLook != null) Destroy(flareLook);
            foreach (var circle in circles) if (circle?.glowLook != null) Destroy(circle.glowLook);
        }
    }
}
