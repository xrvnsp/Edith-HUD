using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace SuryaMR
{
    /// <summary>
    /// Armoured gauntlets worn over the tracked hands. The plates are built here in code, fly on one after another
    /// (the suit-up), and follow the hand model's bones. Holding an open palm out charges the core in it; a push
    /// forward, or holding on a moment longer, fires it.
    /// </summary>
    public sealed class ArmourSuit : MonoBehaviour
    {
        [Tooltip("What provides the hands: any component that implements IHandRoots.")]
        [SerializeField] MonoBehaviour tracking;
        [SerializeField] TrackedHandPoseProvider hands;
        [SerializeField] Transform head;
        [SerializeField] Shader paint;
        [SerializeField] Shader glow;

        /// <summary>No blast is charged this near to it, so that reaching for a button does not fire.</summary>
        public Transform KeepClearOf { get; set; }

        public bool Worn { get; private set; }

        const float ChargeSeconds = 0.9f, HoldAfterCharge = 1f, PushSpeed = 0.45f, Range = 3f;

        // How a piece appears during the suit-up. Slide: it starts out of place, offset and rolled, and ratchets in
        // with a few hard stops, like a mechanism locking. Pop: it snaps in place with a small overshoot.
        enum Grow { Slide, Pop }

        // The whole assembly runs about this long; everything below is timed against it.
        const float SuitSeconds = 2.4f;

        static readonly Color Red = new Color(0.6f, 0.025f, 0.035f), Gold = new Color(0.92f, 0.62f, 0.2f),
            Steel = new Color(0.22f, 0.25f, 0.29f), Core = new Color(0.55f, 0.95f, 1f);

        class Piece
        {
            public Transform at;
            public float delay, seconds;
            public Grow grow;
            public Vector3 slide; // Slide only: where it starts, relative to its place, in its own directions
            public float roll;    // Slide only: how far it starts turned about its length, in degrees
        }

        class Segment
        {
            public Piece piece;
            public XRHandJointID a, b;
        }

        class Hand
        {
            public HandSide side;
            public GameObject root;
            public readonly Dictionary<XRHandJointID, Transform> joints = new Dictionary<XRHandJointID, Transform>();
            public readonly List<Piece> pieces = new List<Piece>();
            public readonly List<Segment> segments = new List<Segment>();
            public readonly List<(Piece piece, XRHandJointID joint)> studs = new List<(Piece, XRHandJointID)>();
            public Piece back, palm, cuff, core;
            public bool shaped; // the back and palm plates are fitted to this hand once per suit-up
            public LineRenderer chargeRing;
            public float suitStart = -1f;
            public int clanks;

            public float charge, ready, rest;
            public bool mustRelax;
            public Transform glow;      // the light gathering in the palm
            public Material glowLook;
            public ParticleSystem pull; // sparks drawn into the palm while it charges
            public bool pressed;        // a snap: thumb and middle finger pressed together...
            public float pressedAt, releasedAt, palmAtRelease, snapCool;
            public readonly Queue<(float time, Vector3 position)> history = new Queue<(float, Vector3)>();
        }

        class Beam
        {
            public GameObject root;
            public LineRenderer halo, mid, core;
            public Transform muzzle, impact;
            public readonly List<LineRenderer> rings = new List<LineRenderer>();
            public Vector3 from, direction, side;
            public float born;
        }

        readonly Hand[] worn = new Hand[2];
        readonly bool[] unfit = new bool[2];
        readonly List<Beam> beams = new List<Beam>();
        Material red, gold, steel, shine, flare, streak;
        ParticleSystem sparks;
        Mesh square;

        /// <summary>Raised when a finger snap is seen, with where the fingers are.</summary>
        public event System.Action<Vector3> Snapped;
        AudioSource sound;
        AudioClip clank, chargeUp, blast;

        void Awake()
        {
            // Smooth edges: without this the plates' outlines step.
            if (QualitySettings.antiAliasing < 4) QualitySettings.antiAliasing = 4;
            red = Paint(Red, 90f, 0.45f);
            gold = Paint(Gold, 60f, 0.25f);
            steel = Paint(Steel, 30f, 0.15f);
            shine = new Material(glow);
            flare = Glow.Material(Glow.Soft);
            streak = Glow.Material(Glow.Streak);
            square = Glow.Square();
            sparks = Spray();
            sound = gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 0f;
            clank = Sound("Clank", 0.16f, Clank);
            chargeUp = Sound("Charge", ChargeSeconds, Charge);
            blast = Sound("Blast", 0.7f, Blast);
        }

        Material Paint(Color colour, float gloss, float coat)
        {
            var material = new Material(paint);
            material.color = colour;
            material.SetFloat("_Gloss", gloss);
            material.SetFloat("_Coat", coat);
            return material;
        }

        void OnEnable() => Application.onBeforeRender += Follow;
        void OnDisable() => Application.onBeforeRender -= Follow;

        public void SuitUp()
        {
            Worn = true;
            hands.ShowHandMeshes(false);
            foreach (var hand in worn)
                if (hand != null) { hand.suitStart = -1f; hand.clanks = 0; hand.shaped = false; hand.root.SetActive(false); }
        }

        public void TakeOff()
        {
            Worn = false;
            sound.Stop();
            sparks.Clear();
            AgeBeams(true);
            hands.ShowHandMeshes(true);
            foreach (var hand in worn)
                if (hand != null) { hand.root.SetActive(false); hand.charge = 0f; hand.ready = 0f; }
        }

        void Update()
        {
            var roots = tracking as IHandRoots;
            if (roots == null) return;
            for (int i = 0; i < 2; i++)
                if (worn[i] == null && !unfit[i]) worn[i] = Build((HandSide)i, roots.HandRoot(i));

            foreach (var hand in worn)
            {
                if (hand == null) continue;
                if (Worn && hands.IsValid(hand.side)) Snaps(hand);
                else hand.pressed = false;
                bool shown = Worn && hands.IsValid(hand.side);
                if (hand.root.activeSelf != shown) hand.root.SetActive(shown);
                if (!shown) { hand.charge = 0f; hand.ready = 0f; hand.history.Clear(); continue; }
                if (hand.suitStart < 0f) hand.suitStart = Time.time; // first seen since the suit was called
                Clanks(hand);
                Aim(hand);
            }
            AgeBeams();
        }

        void LateUpdate() => Follow();

        // ------------------------------------------------------------------ following the hand

        // Also just before drawing, after the hand model has taken the newest pose.
        [BeforeRenderOrder(200)]
        void Follow()
        {
            foreach (var hand in worn)
                if (hand != null && hand.root.activeSelf) Follow(hand);
        }

        static Vector3 At(Hand hand, XRHandJointID id) => hand.joints[id].position;

        // The hand's own directions: toward the fingers, toward the thumb, and out of its back.
        static void Frame(Hand hand, out Vector3 forward, out Vector3 across, out Vector3 back)
        {
            forward = (At(hand, XRHandJointID.MiddleProximal) - At(hand, XRHandJointID.Wrist)).normalized;
            across = (At(hand, XRHandJointID.IndexProximal) - At(hand, XRHandJointID.LittleProximal)).normalized;
            back = (hand.side == HandSide.Right ? Vector3.Cross(across, forward) : Vector3.Cross(forward, across))
                .normalized;
        }

        void Follow(Hand hand)
        {
            Frame(hand, out Vector3 forward, out Vector3 across, out Vector3 back);
            Vector3 wrist = At(hand, XRHandJointID.Wrist);
            Quaternion along = Quaternion.LookRotation(forward, back);

            foreach (var segment in hand.segments)
            {
                Vector3 a = At(hand, segment.a), b = At(hand, segment.b), bone = b - a;
                float length = bone.magnitude;
                if (length < 1e-4f) continue;
                Vector3 up = Vector3.ProjectOnPlane(hand.joints[segment.a].up, bone);
                if (up.sqrMagnitude < 1e-4f) up = back;
                Place(hand, segment.piece, (a + b) * 0.5f, Quaternion.LookRotation(bone, up), new Vector3(1f, 1f, length));
            }
            foreach (var (piece, joint) in hand.studs)
                Place(hand, piece, At(hand, joint), hand.joints[joint].rotation, Vector3.one);

            Vector3 centre = Vector3.Lerp(wrist, At(hand, XRHandJointID.MiddleProximal), 0.55f);
            if (!hand.shaped) Shape(hand, wrist, centre, forward, across, back, along);
            Place(hand, hand.back, centre, along, Vector3.one);
            Place(hand, hand.palm, centre, along, Vector3.one);
            Place(hand, hand.cuff, wrist - forward * 0.048f, along, Vector3.one);
            Place(hand, hand.core, centre - back * 0.0165f, Quaternion.LookRotation(back, forward),
                Vector3.one * (1f + hand.charge * 0.35f + (hand.charge >= 1f ? 0.06f * Mathf.Sin(Time.time * 30f) : 0f)));
        }

        // Puts a piece where it belongs, or part-grown while the suit is still assembling over the hand.
        static void Place(Hand hand, Piece piece, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            float t = Mathf.Clamp01((Time.time - hand.suitStart - piece.delay) / piece.seconds);
            bool shown = t > 0f;
            if (piece.at.gameObject.activeSelf != shown) piece.at.gameObject.SetActive(shown);
            if (!shown) return;

            switch (piece.grow)
            {
                case Grow.Slide:
                    float ratchet = Ratchet(t), left = 1f - ratchet;
                    position += rotation * piece.slide * left;
                    rotation *= Quaternion.AngleAxis(piece.roll * left, Vector3.forward);
                    scale *= Mathf.Lerp(0.85f, 1f, ratchet);
                    break;
                default:
                    // A small overshoot, as if it snapped into place.
                    float c = 2.2f, back = 1f + (c + 1f) * Mathf.Pow(t - 1f, 3f) + c * Mathf.Pow(t - 1f, 2f);
                    scale *= Mathf.Max(back, 0.001f);
                    break;
            }
            piece.at.SetPositionAndRotation(position, rotation);
            piece.at.localScale = scale;
        }

        // One fast move that overshoots a little and settles, so a plate seems to snap into its latch.
        static float Ratchet(float t)
        {
            if (t >= 1f) return 1f;
            const float c = 1.4f;
            float u = t - 1f;
            return 1f + (c + 1f) * u * u * u + c * u * u;
        }

        // ------------------------------------------------------------------ building

        Hand Build(HandSide side, Transform model)
        {
            if (model == null) return null;
            var driver = model.GetComponent<XRHandSkeletonDriver>();
            if (driver == null) return null;

            var hand = new Hand { side = side };
            foreach (var reference in driver.jointTransformReferences)
                if (reference.jointTransform != null) hand.joints[reference.xrHandJointID] = reference.jointTransform;

            var fingers = new[]
            {
                new[] { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
                new[] { XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
                new[] { XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
                new[] { XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
                new[] { XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip }
            };
            if (!hand.joints.ContainsKey(XRHandJointID.Wrist)) return null;
            foreach (var finger in fingers)
                foreach (var id in finger)
                    if (!hand.joints.ContainsKey(id))
                    {
                        Debug.LogError($"[ArmourSuit] The {side} hand model has no {id} bone.", this);
                        unfit[(int)side] = true;
                        return null;
                    }

            hand.root = new GameObject($"{side} gauntlet");
            hand.root.transform.SetParent(transform, false);

            // The suit assembles from the fingertips: each finger's plates slide on and lock one after
            // another back toward the knuckle, then the back and palm close over the hand, then the cuff locks on.
            const float Run = 0.25f;
            hand.back = Make(hand, "Back", 1.0f, Grow.Slide, 0.4f, new Vector3(0f, 0.05f, 0.02f), 25f);
            hand.palm = Make(hand, "Palm", 1.08f, Grow.Slide, 0.4f, new Vector3(0f, -0.05f, 0.02f), -25f);
            hand.cuff = Make(hand, "Cuff", 1.4f, Grow.Slide, 0.45f, new Vector3(0f, 0f, -0.09f), 40f);
            Cuff(hand.cuff.at);

            for (int f = 0; f < fingers.Length; f++)
            {
                bool thumb = f == 0, little = f == 4;
                float radius = thumb ? 0.0142f : little ? 0.0094f : 0.0109f;
                for (int s = 0; s < 3; s++)
                {
                    float r = radius * (1f - 0.1f * s);
                    float start = f * 0.05f + (2 - s) * Run;
                    var piece = Make(hand, $"Plate {f}.{s}", start, Grow.Slide, 0.3f, new Vector3(0f, 0.04f, 0.03f), 55f);
                    Armour(piece.at, r, s == 2);
                    hand.segments.Add(new Segment { piece = piece, a = fingers[f][s], b = fingers[f][s + 1] });
                    if (s == 0) continue;
                    var hinge = Make(hand, $"Hinge {f}.{s}", start + 0.25f, Grow.Pop, 0.2f);
                    Hinge(hinge.at, r);
                    hand.studs.Add((hinge, fingers[f][s]));
                }
                if (thumb) continue;
                var guard = Make(hand, $"Knuckle {f}", f * 0.05f + 0.85f, Grow.Pop, 0.2f);
                Child(guard.at, "Guard", ArmourShapes.Dome(radius * 0.74f, radius * 0.36f, radius * 0.98f), gold,
                    new Vector3(0f, radius * 0.84f, 0f));
                hand.studs.Add((guard, fingers[f][0]));
            }

            hand.core = Make(hand, "Core", 1.85f, Grow.Pop, 0.3f);
            // Light gathering in the palm, and sparks pulled into it, while the blast charges.
            hand.glowLook = new Material(flare);
            hand.glow = new GameObject("Palm light", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            hand.glow.SetParent(hand.root.transform, false);
            hand.glow.GetComponent<MeshFilter>().sharedMesh = square;
            hand.glow.GetComponent<MeshRenderer>().sharedMaterial = hand.glowLook;
            hand.glow.gameObject.SetActive(false);
            hand.pull = Gather(hand.root.transform);
            Repulsor(hand);

            hand.root.SetActive(false);
            return hand;
        }

        Piece Make(Hand hand, string name, float delay, Grow grow, float seconds, Vector3 slide = default, float roll = 0f)
        {
            var at = new GameObject(name).transform;
            at.SetParent(hand.root.transform, false);
            var piece = new Piece { at = at, delay = delay, seconds = seconds, grow = grow, slide = slide, roll = roll };
            hand.pieces.Add(piece);
            return piece;
        }

        static Transform Child(Transform parent, string name, Mesh mesh, Material material, Vector3 at = default)
        {
            var made = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)).transform;
            made.SetParent(parent, false);
            made.localPosition = at;
            made.GetComponent<MeshFilter>().sharedMesh = mesh;
            made.GetComponent<MeshRenderer>().sharedMaterial = material;
            return made;
        }

        static ArmourShapes.Ring R(float z, float radius, float shade = 1f) =>
            new ArmourShapes.Ring(z, radius, radius, shade);

        // One finger segment, one unit long (it is scaled to the bone): a dark sleeve, a painted shell over it and
        // a raised plate along the top. The last segment closes in a rounded tip.
        void Armour(Transform on, float r, bool tip)
        {
            Child(on, "Sleeve", ArmourShapes.Turned(new[]
                { R(-0.52f, r * 0.55f, 0.5f), R(-0.46f, r * 0.82f, 0.7f), R(0.4f, r * 0.76f, 0.7f), R(0.5f, r * 0.5f, 0.5f) }), steel);

            var shell = tip
                ? new[]
                {
                    R(-0.43f, r * 0.8f, 0.35f), R(-0.42f, r * 0.97f, 0.8f), R(-0.36f, r * 1.04f), R(-0.14f, r * 1.02f),
                    R(0.12f, r * 0.96f), R(0.3f, r * 0.88f), R(0.42f, r * 0.74f), R(0.5f, r * 0.55f),
                    R(0.55f, r * 0.3f), R(0.57f, 0.0002f)
                }
                : new[]
                {
                    R(-0.43f, r * 0.8f, 0.35f), R(-0.42f, r * 0.96f, 0.8f), R(-0.36f, r * 1.05f), R(-0.2f, r * 1.05f),
                    R(0.04f, r * 0.98f), R(0.26f, r * 0.95f), R(0.37f, r * 0.97f), R(0.41f, r * 0.92f, 0.8f),
                    R(0.42f, r * 0.76f, 0.35f)
                };
            Child(on, "Shell", ArmourShapes.Turned(shell), tip ? gold : red);

            // A lip at each end gives the top plate thickness.
            Child(on, "Top", ArmourShapes.Turned(new[]
            {
                R(-0.34f, r * 1.02f, 0.3f), R(-0.33f, r * 1.14f, 0.85f), R(-0.28f, r * 1.19f), R(-0.08f, r * 1.17f),
                R(0.12f, r * 1.1f), R(0.22f, r * 1.07f, 0.85f), R(0.24f, r * 0.94f, 0.3f)
            }, 28f, 152f), red);

            if (!tip)
                Child(on, "Band", ArmourShapes.Turned(new[]
                    { R(0.28f, r * 0.95f, 0.6f), R(0.3f, r * 1.04f), R(0.34f, r * 1.04f), R(0.36f, r * 0.96f, 0.6f) }), gold);
        }

        // The pivot between two segments: a pin across the finger with a small cap on each side.
        void Hinge(Transform on, float r)
        {
            var pin = ArmourShapes.Turned(new[]
            {
                R(-r * 1.04f, 0.0002f, 0.6f), R(-r * 1.02f, r * 0.42f), R(-r * 0.86f, r * 0.62f), R(r * 0.86f, r * 0.62f),
                R(r * 1.02f, r * 0.42f), R(r * 1.04f, 0.0002f, 0.6f)
            });
            Child(on, "Pin", pin, steel).localRotation = Quaternion.Euler(0f, 90f, 0f);
            foreach (float side in new[] { -1f, 1f })
                Child(on, "Cap", ArmourShapes.Dome(r * 0.34f, r * 0.34f, r * 0.14f), gold, new Vector3(side * r * 1.04f, 0f, 0f))
                    .localRotation = Quaternion.Euler(0f, 90f, 0f);
        }

        // The forearm piece: an oval, flaring toward the elbow, with grooves, a top plate and two bands.
        void Cuff(Transform on)
        {
            ArmourShapes.Ring O(float z, float x, float y, float shade = 1f) => new ArmourShapes.Ring(z, x, y, shade);
            Child(on, "Shell", ArmourShapes.Turned(new[]
            {
                O(-0.058f, 0.037f, 0.031f, 0.3f), O(-0.056f, 0.0425f, 0.0355f), O(-0.05f, 0.044f, 0.037f),
                O(-0.044f, 0.043f, 0.036f), O(-0.042f, 0.0405f, 0.0335f, 0.4f), O(-0.04f, 0.0428f, 0.0355f),
                O(-0.022f, 0.0418f, 0.0342f), O(0f, 0.0388f, 0.0312f), O(0.016f, 0.0368f, 0.0294f),
                O(0.018f, 0.0345f, 0.0274f, 0.4f), O(0.02f, 0.0368f, 0.0294f), O(0.034f, 0.0358f, 0.0284f),
                O(0.045f, 0.034f, 0.027f), O(0.049f, 0.029f, 0.023f, 0.3f)
            }), red);
            Child(on, "Top", ArmourShapes.Turned(new[]
            {
                O(-0.036f, 0.0425f, 0.035f, 0.3f), O(-0.034f, 0.046f, 0.0392f, 0.85f), O(-0.026f, 0.0465f, 0.0398f),
                O(-0.004f, 0.0428f, 0.0358f), O(0.01f, 0.0405f, 0.0332f, 0.85f), O(0.013f, 0.037f, 0.0298f, 0.3f)
            }, 42f, 138f), red);
            foreach (var (z, x, y) in new[] { (-0.05f, 0.0442f, 0.0372f), (0.04f, 0.0352f, 0.0278f) })
                Child(on, "Band", ArmourShapes.Turned(new[]
                {
                    O(z - 0.0045f, x * 0.99f, y * 0.99f, 0.6f), O(z - 0.003f, x + 0.0014f, y + 0.0014f),
                    O(z + 0.003f, x + 0.0014f, y + 0.0014f), O(z + 0.0045f, x * 0.99f, y * 0.99f, 0.6f)
                }), gold);
        }

        // Fits the plates over the back and palm to this hand. The palm hardly changes shape, so once is enough.
        void Shape(Hand hand, Vector3 wrist, Vector3 centre, Vector3 forward, Vector3 across, Vector3 back,
            Quaternion along)
        {
            hand.shaped = true;
            var piece = new[] { hand.back.at, hand.palm.at };
            foreach (var at in piece)
                for (int i = at.childCount - 1; i >= 0; i--)
                {
                    var child = at.GetChild(i).gameObject;
                    Object.Destroy(child.GetComponent<MeshFilter>().sharedMesh);
                    child.transform.SetParent(null);
                    Object.Destroy(child);
                }

            var inverse = Quaternion.Inverse(along);
            Vector3 Local(Vector3 world) => inverse * (world - centre);
            Vector3 Knuckle(XRHandJointID id) => Vector3.Lerp(wrist, At(hand, id), 0.91f);

            // The edge along the knuckles, thumb side first, and the edge at the wrist.
            var top = new[]
            {
                Local(Knuckle(XRHandJointID.IndexProximal) + across * 0.012f),
                Local(Knuckle(XRHandJointID.IndexProximal)),
                Local(Knuckle(XRHandJointID.MiddleProximal) + forward * 0.002f),
                Local(Knuckle(XRHandJointID.RingProximal)),
                Local(Knuckle(XRHandJointID.LittleProximal)),
                Local(Knuckle(XRHandJointID.LittleProximal) - across * 0.01f)
            };
            Vector3 thumbSide = Local(wrist + across * 0.029f - forward * 0.004f);
            Vector3 littleSide = Local(wrist - across * 0.027f - forward * 0.004f);
            Vector3 up = inverse * back;

            Vector3 Flat(float u, float v) => Vector3.Lerp(Vector3.Lerp(thumbSide, littleSide, u), Curve(top, u), v);
            // Rounded over at every edge.
            float Round(float t) => Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(Mathf.Abs(2f * t - 1f), 4f)));
            float Height(float u, float v) => 0.002f + 0.0165f * Round(u * 0.96f + 0.02f) * Mathf.Lerp(0.55f, 1f, Round(v));
            float Inner(float u) => Mathf.Lerp(0.16f, 0.84f, u);
            float Deep(float v) => Mathf.Lerp(0.1f, 0.84f, v);
            Vector3 Back(float u, float v) => Flat(u, v) + up * Height(u, v);
            Vector3 Panel(float u, float v) =>
                Back(Inner(u), Deep(v)) + up * (0.0008f + 0.0032f * Round(u) * Round(v));
            Vector3 PalmSide(float u, float v) => Flat(u, v) - up * (0.003f + 0.0105f * Round(u) * Mathf.Lerp(0.6f, 1f, Round(v)));
            float Edges(float u, float v) => Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u, v, 1f - v) * 9f));

            Vector3[] Line(System.Func<float, Vector3> at)
            {
                var path = new Vector3[25];
                for (int i = 0; i < path.Length; i++) path[i] = at(i / (path.Length - 1f));
                return path;
            }

            Child(hand.back.at, "Base", ArmourShapes.Sheet(29, 21, Back, up, Edges), red);
            Child(hand.back.at, "Panel", ArmourShapes.Sheet(23, 19, Panel, up, Edges), red);
            // Seams round the raised panel, a gold trim behind the knuckles and along the wrist.
            foreach (var seam in new[]
                     {
                         Line(t => Panel(0f, t)), Line(t => Panel(1f, t)), Line(t => Panel(t, 0f)), Line(t => Panel(t, 1f))
                     })
                Child(hand.back.at, "Seam", ArmourShapes.Bead(seam, 0.0008f, 0.35f), steel);
            Child(hand.back.at, "Knuckle trim", ArmourShapes.Bead(Line(t => Back(Mathf.Lerp(0.04f, 0.96f, t), 0.93f) +
                up * 0.0006f), 0.0017f), gold);
            Child(hand.back.at, "Wrist trim", ArmourShapes.Bead(Line(t => Back(Mathf.Lerp(0.05f, 0.95f, t), 0.05f) +
                up * 0.0006f), 0.0017f), gold);
            Child(hand.back.at, "Chevron", ArmourShapes.Bead(Line(t =>
                Panel(Mathf.Lerp(0.08f, 0.92f, t), 0.86f - 0.2f * (1f - Mathf.Abs(2f * t - 1f))) + up * 0.0005f),
                0.0011f), gold);
            var emblem = Child(hand.back.at, "Emblem", ArmourShapes.Torus(0.0076f, 0.0017f), gold,
                Panel(0.5f, 0.4f) + up * 0.001f);
            emblem.localRotation = Quaternion.LookRotation(up, Vector3.forward);
            Child(emblem, "Stone", ArmourShapes.Dome(0.0064f, 0.0064f, 0.0022f), steel);

            // The sides and the knuckle end close the gap between the two plates.
            foreach (float u in new[] { 0f, 1f })
            {
                Vector3 outward = (Flat(u, 0.5f) - Flat(0.5f, 0.5f)).normalized;
                Vector3 Side(float t, float v) =>
                    Vector3.Lerp(Back(u, v), PalmSide(u, v), t) + outward * (0.0032f * Mathf.Sin(t * Mathf.PI));
                Child(hand.back.at, "Side", ArmourShapes.Sheet(9, 21, Side, outward,
                    (t, v) => Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(Mathf.Min(t, 1f - t) * 5f))), red);
                Child(hand.back.at, "Side seam", ArmourShapes.Bead(Line(v => Side(0.5f, v) + outward * 0.0002f), 0.0008f, 0.3f),
                    steel);
            }
            Child(hand.palm.at, "Knuckle end",
                ArmourShapes.Sheet(29, 5, (u, t) => Vector3.Lerp(Back(u, 1f), PalmSide(u, 1f), t), Vector3.forward,
                    (u, t) => 0.55f), steel);

            Child(hand.palm.at, "Base", ArmourShapes.Sheet(29, 21, PalmSide, -up, Edges), steel);
            foreach (float u in new[] { 0.03f, 0.97f })
                Child(hand.palm.at, "Edge", ArmourShapes.Bead(Line(t => PalmSide(u, Mathf.Lerp(0.04f, 0.96f, t))), 0.0022f), red);
            foreach (float v in new[] { 0.24f, 0.8f })
                Child(hand.palm.at, "Groove", ArmourShapes.Bead(Line(t => PalmSide(Mathf.Lerp(0.1f, 0.9f, t), v) -
                    up * 0.0004f), 0.0009f, 0.3f), steel);
        }

        // A smooth line through the points.
        static Vector3 Curve(Vector3[] points, float t)
        {
            float at = Mathf.Clamp01(t) * (points.Length - 1);
            int i = Mathf.Min((int)at, points.Length - 2);
            float f = at - i;
            Vector3 a = points[Mathf.Max(i - 1, 0)], b = points[i], c = points[i + 1],
                d = points[Mathf.Min(i + 2, points.Length - 1)];
            return 0.5f * (2f * b + (c - a) * f + (2f * a - 5f * b + 4f * c - d) * f * f +
                           (3f * b - a - 3f * c + d) * f * f * f);
        }

        // The core in the palm: a glowing lens in two metal rings.
        void Repulsor(Hand hand)
        {
            var on = hand.core.at;
            Child(on, "Seat", ArmourShapes.Torus(0.0235f, 0.0032f), gold);
            Child(on, "Inner ring", ArmourShapes.Torus(0.0158f, 0.0019f), steel, new Vector3(0f, 0f, -0.0012f));
            Child(on, "Halo", Disc(0.033f, Core, 0f), shine, new Vector3(0f, 0f, -0.002f));
            Child(on, "Lens", Disc(0.015f, Color.white, 0.85f), shine, new Vector3(0f, 0f, -0.0024f));
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                Child(on, "Stud", ArmourShapes.Dome(0.0019f, 0.0019f, 0.0012f), steel,
                    new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.0235f + Vector3.back * 0.0031f);
            }
            Line(on, "Rim", 0.0196f, 360f, 0.0022f, Core).transform.localPosition = new Vector3(0f, 0f, -0.0022f);
            hand.chargeRing = Line(on, "Charge", 0.031f, 0f, 0.0036f, Core);
            hand.chargeRing.transform.localPosition = new Vector3(0f, 0f, -0.0042f);
        }

        // A disc in XY, brightest at the middle. edge is the rim's opacity.
        static Mesh Disc(float radius, Color colour, float edge)
        {
            const int steps = 48;
            var vertices = new Vector3[steps + 1];
            var colours = new Color[steps + 1];
            var triangles = new int[steps * 3];
            colours[0] = colour;
            for (int i = 0; i < steps; i++)
            {
                float angle = i * Mathf.PI * 2f / steps;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                colours[i + 1] = new Color(colour.r, colour.g, colour.b, edge);
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = (i + 1) % steps + 1;
            }
            var mesh = new Mesh { vertices = vertices, colors = colours, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }

        LineRenderer Line(Transform parent, string name, float radius, float sweep, float width, Color colour)
        {
            var made = new GameObject(name).transform;
            made.SetParent(parent, false);
            var line = made.gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.sharedMaterial = shine;
            line.widthMultiplier = width;
            line.startColor = line.endColor = colour;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            Arc(line, radius, sweep);
            return line;
        }

        static void Arc(LineRenderer line, float radius, float sweep)
        {
            const int steps = 64;
            line.enabled = sweep > 0f;
            line.positionCount = steps + 1;
            for (int i = 0; i <= steps; i++)
            {
                float angle = (90f - sweep * i / steps) * Mathf.Deg2Rad;
                line.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f));
            }
        }

        // ------------------------------------------------------------------ the palm blast

        bool SuitedUp(Hand hand) => Time.time - hand.suitStart > SuitSeconds;

        void Aim(Hand hand)
        {
            Frame(hand, out _, out _, out Vector3 back);
            Vector3 wrist = At(hand, XRHandJointID.Wrist);
            Vector3 palm = Vector3.Lerp(wrist, At(hand, XRHandJointID.MiddleProximal), 0.55f);
            Vector3 away = (palm - head.position).normalized;

            hand.history.Enqueue((Time.time, palm));
            while (hand.history.Count > 1 && Time.time - hand.history.Peek().time > 0.12f) hand.history.Dequeue();

            // An open hand, held out, its palm turned away from the wearer.
            bool open = Open(hand, XRHandJointID.IndexTip, XRHandJointID.IndexProximal) &&
                        Open(hand, XRHandJointID.MiddleTip, XRHandJointID.MiddleProximal) &&
                        Open(hand, XRHandJointID.RingTip, XRHandJointID.RingProximal) &&
                        Open(hand, XRHandJointID.LittleTip, XRHandJointID.LittleProximal);
            bool aimed = SuitedUp(hand) && open && Vector3.Dot(-back, away) > 0.6f &&
                         Vector3.Distance(head.position, palm) > 0.28f &&
                         (KeepClearOf == null || !KeepClearOf.gameObject.activeInHierarchy ||
                          Vector3.Distance(KeepClearOf.position, palm) > 0.2f);

            if (hand.mustRelax)
            {
                // After a shot the hand has to close or turn away before the next.
                hand.rest = aimed ? 0f : hand.rest + Time.deltaTime;
                if (hand.rest > 0.3f) hand.mustRelax = false;
                aimed = false;
            }

            if (aimed && hand.charge <= 0f) sound.PlayOneShot(chargeUp, 0.5f);
            // A dropped reading or two only lets the charge sag.
            hand.charge = Mathf.Clamp01(hand.charge + Time.deltaTime / (aimed ? ChargeSeconds : -0.3f));
            Arc(hand.chargeRing, 0.031f, hand.charge * 360f);
            Gather(hand, palm - back * 0.03f);
            if (hand.charge < 1f || !aimed) { hand.ready = 0f; return; }

            hand.ready += Time.deltaTime;
            var oldest = hand.history.Peek();
            float span = Time.time - oldest.time;
            bool pushed = span > 0.05f && Vector3.Dot((palm - oldest.position) / span, away) > PushSpeed;
            if (!pushed && hand.ready < HoldAfterCharge) return;

            Fire(palm - back * 0.02f, (away - back).normalized);
            hand.charge = hand.ready = hand.rest = 0f;
            hand.mustRelax = true;
            Arc(hand.chargeRing, 0.031f, 0f);
        }

        static bool Open(Hand hand, XRHandJointID tip, XRHandJointID knuckle)
        {
            Vector3 wrist = At(hand, XRHandJointID.Wrist);
            float palm = Vector3.Distance(wrist, At(hand, knuckle));
            return palm > 1e-4f && Vector3.Distance(wrist, At(hand, tip)) / palm > 1.7f;
        }

        // Light gathering in the palm, and sparks pulled in, growing with the charge.
        void Gather(Hand hand, Vector3 at)
        {
            bool on = hand.charge > 0.02f;
            hand.glow.gameObject.SetActive(on);
            var emission = hand.pull.emission;
            emission.rateOverTime = on ? hand.charge * 140f : 0f;
            if (!on) return;
            float pulse = hand.charge >= 1f ? 1f + 0.18f * Mathf.Sin(Time.time * 42f) : 1f;
            hand.glow.SetPositionAndRotation(at, Quaternion.LookRotation(at - head.position));
            hand.glow.localScale = Vector3.one * ((0.025f + 0.1f * hand.charge * hand.charge) * pulse);
            hand.glowLook.SetColor("_Tint", Core * (0.4f + hand.charge * 1.6f));
            hand.pull.transform.position = at;
        }

        void Fire(Vector3 from, Vector3 direction)
        {
            sound.PlayOneShot(blast, 0.9f);
            var beam = new Beam { root = new GameObject("Palm blast"), from = from, direction = direction, born = Time.time };
            beam.root.transform.SetParent(transform, false);
            Vector3 side = Vector3.Cross(direction, Vector3.up);
            beam.side = side.sqrMagnitude < 1e-4f ? Vector3.right : side.normalized;
            beam.halo = Bolt(beam.root.transform, "Halo");
            beam.mid = Bolt(beam.root.transform, "Body");
            beam.core = Bolt(beam.root.transform, "Core");
            beam.muzzle = Flash(beam.root.transform, "Muzzle flash");
            beam.impact = Flash(beam.root.transform, "End flash");
            for (int i = 0; i < 3; i++)
            {
                var ring = Line(beam.root.transform, "Wave", 0.05f, 360f, 0.005f, Core);
                ring.transform.rotation = Quaternion.LookRotation(direction);
                beam.rings.Add(ring);
            }
            sparks.transform.SetPositionAndRotation(from, Quaternion.LookRotation(direction));
            sparks.Emit(140);
            beams.Add(beam);
        }

        LineRenderer Bolt(Transform parent, string name)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.useWorldSpace = true;
            line.alignment = LineAlignment.View;
            line.textureMode = LineTextureMode.Stretch;
            line.positionCount = BoltPoints;
            line.sharedMaterial = streak;
            line.numCapVertices = 0;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        Transform Flash(Transform parent, string name)
        {
            var made = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            made.transform.SetParent(parent, false);
            made.GetComponent<MeshFilter>().sharedMesh = square;
            made.GetComponent<MeshRenderer>().sharedMaterial = new Material(flare);
            made.SetActive(false);
            return made.transform;
        }

        const int BoltPoints = 22;
        const float BoltSpeed = 45f, BoltLife = 0.75f;

        // A bolt between two distances along the shot, wandering a little off the straight line, most in the middle.
        void Crackle(LineRenderer line, Beam beam, float tail, float head, float wander, float seed, Color colour, float width)
        {
            Vector3 up = Vector3.Cross(beam.direction, beam.side);
            for (int i = 0; i < BoltPoints; i++)
            {
                float u = i / (BoltPoints - 1f), along = Mathf.Lerp(tail, head, u);
                float envelope = Mathf.Sin(Mathf.PI * u) * Mathf.Clamp01(along * 8f);
                float time = Time.time * 28f;
                float x = (Mathf.PerlinNoise(along * 9f + time, seed) - 0.5f) * 2f;
                float y = (Mathf.PerlinNoise(along * 9f - time, seed + 31f) - 0.5f) * 2f;
                line.SetPosition(i, beam.from + beam.direction * along + (beam.side * x + up * y) * (wander * envelope));
            }
            line.startColor = line.endColor = colour;
            line.widthMultiplier = width;
        }

        void AgeBeams(bool clear = false)
        {
            for (int i = beams.Count - 1; i >= 0; i--)
            {
                var beam = beams[i];
                float age = Time.time - beam.born;
                if (clear || age >= BoltLife)
                {
                    Destroy(beam.muzzle.GetComponent<MeshRenderer>().sharedMaterial);
                    Destroy(beam.impact.GetComponent<MeshRenderer>().sharedMaterial);
                    Destroy(beam.root);
                    beams.RemoveAt(i);
                    continue;
                }

                // The head runs out to full range almost at once, the beam holds a moment, then thins and fades.
                float head = Mathf.Min(Range, age * BoltSpeed);
                const float hold = 0.16f;
                float tail = 0f;
                float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - hold) / (BoltLife - hold)));
                float flicker = 0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 60f, 3f);
                Crackle(beam.halo, beam, tail, head, 0.03f, 1f, new Color(0.15f, 0.7f, 1f, 0.6f * fade * flicker), 0.14f * (0.5f + 0.5f * fade));
                Crackle(beam.mid, beam, tail, head, 0.012f, 7f, new Color(0.6f, 0.95f, 1f, 0.95f * fade), 0.045f * (0.5f + 0.5f * fade));
                Crackle(beam.core, beam, tail, head, 0.003f, 13f, new Color(1f, 1f, 1f, fade), 0.014f * (0.5f + 0.5f * fade));

                Billboard(beam.muzzle, beam.from, age < 0.2f, 0.06f + age * 1.6f, Color.white * (4f * Mathf.Pow(1f - age / 0.2f, 2f)));
                float landed = age - Range / BoltSpeed;
                Billboard(beam.impact, beam.from + beam.direction * Range, landed > 0f && landed < 0.4f,
                    0.12f + landed * 1.4f, Core * (3f * Mathf.Pow(Mathf.Clamp01(1f - landed / 0.4f), 2f)));

                for (int r = 0; r < beam.rings.Count; r++)
                {
                    float along = Mathf.Clamp01(age / 0.55f - r * 0.12f);
                    var ring = beam.rings[r];
                    ring.transform.position = beam.from + beam.direction * (along * Range);
                    ring.transform.localScale = Vector3.one * (0.3f + along * 2.4f);
                    ring.startColor = ring.endColor = new Color(Core.r, Core.g, Core.b, along > 0f ? 0.7f * fade * (1f - along) : 0f);
                }
            }
        }

        void Billboard(Transform at, Vector3 position, bool visible, float size, Color tint)
        {
            if (at.gameObject.activeSelf != visible) at.gameObject.SetActive(visible);
            if (!visible) return;
            at.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position));
            at.localScale = Vector3.one * size;
            at.GetComponent<MeshRenderer>().sharedMaterial.SetColor("_Tint", tint);
        }

        // Sparks thrown out along the shot. One system, fired with Emit.
        ParticleSystem Spray()
        {
            var ps = NewParticles("Blast sparks");
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 6.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.007f, 0.02f);
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white, Core);
            main.gravityModifier = 0.25f;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 15f;
            shape.radius = 0.012f;
            var shrink = ps.sizeOverLifetime;
            shrink.enabled = true;
            shrink.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.15f)));
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 3f;
            renderer.velocityScale = 0.035f;
            return ps;
        }

        // Specks drawn in toward the palm while it charges.
        ParticleSystem Gather(Transform parent)
        {
            var ps = NewParticles("Charge sparks");
            ps.transform.SetParent(parent, false);
            var main = ps.main;
            main.startLifetime = 0.3f;
            main.startSpeed = -0.24f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.003f, 0.007f);
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white, Core);
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.075f;
            shape.radiusThickness = 0f;
            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            ps.Play();
            return ps;
        }

        ParticleSystem NewParticles(string name)
        {
            var made = new GameObject(name, typeof(ParticleSystem));
            made.transform.SetParent(transform, false);
            var ps = made.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var emission = ps.emission;
            emission.enabled = false;
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Core, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            var renderer = made.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = flare;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        // ------------------------------------------------------------------ the finger snap

        // Thumb and middle finger pressed together, then the middle finger flicked down onto the palm.
        void Snaps(Hand hand)
        {
            if (Time.time < hand.snapCool) { hand.pressed = false; return; }
            Vector3 thumb = At(hand, XRHandJointID.ThumbTip), middle = At(hand, XRHandJointID.MiddleTip);
            Vector3 palm = Vector3.Lerp(At(hand, XRHandJointID.Wrist), At(hand, XRHandJointID.MiddleProximal), 0.55f);
            float gap = Vector3.Distance(thumb, middle), toPalm = Vector3.Distance(middle, palm);

            if (!hand.pressed)
            {
                if (gap >= 0.024f) return;
                hand.pressed = true;
                hand.pressedAt = Time.time;
                hand.releasedAt = -1f;
                return;
            }
            if (hand.releasedAt < 0f)
            {
                if (gap > 0.04f) { hand.releasedAt = Time.time; hand.palmAtRelease = toPalm; }
                else if (Time.time - hand.pressedAt > 2f) hand.pressed = false; // only holding them together
                return;
            }
            // Released: the finger has to arrive at the palm quickly. Closing a fist slowly does not count.
            if (toPalm < 0.06f && hand.palmAtRelease - toPalm > 0.012f)
            {
                hand.pressed = false;
                hand.snapCool = Time.time + 3f;
                Snapped?.Invoke(middle);
            }
            else if (Time.time - hand.releasedAt > 0.3f) hand.pressed = false;
        }

        /// <summary>Does what a snap does, for trying it without a hand.</summary>
        public void Snap() => Snapped?.Invoke(head.position + head.forward * 0.5f);

        // ------------------------------------------------------------------ sounds, made rather than recorded

        void Clanks(Hand hand)
        {
            float since = Time.time - hand.suitStart;
            // One clank as each stage locks: the tips, the middle plates, the knuckle plates, knuckle guards, the
            // back, the palm, the cuff and the core.
            var at = new[] { 0.2f, 0.4f, 0.6f, 0.85f, 1.1f, 1.2f, 1.6f, 1.95f, 2.1f };
            while (hand.clanks < at.Length && since >= at[hand.clanks])
            {
                sound.PlayOneShot(clank, 0.45f);
                hand.clanks++;
            }
        }

        const int Rate = 44100;

        static AudioClip Sound(string name, float seconds, System.Func<float, float, float> wave)
        {
            var samples = new float[Mathf.CeilToInt(seconds * Rate)];
            var random = new System.Random(7);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = Mathf.Clamp(wave((float)i / Rate, (float)random.NextDouble() * 2f - 1f), -1f, 1f);
            var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        static float Tone(float hertz, float t) => Mathf.Sin(2f * Mathf.PI * hertz * t);

        static float Clank(float t, float noise) =>
            (Tone(910f, t) + Tone(1430f, t) * 0.7f + Tone(2270f, t) * 0.4f) * 0.3f * Mathf.Exp(-t * 34f) +
            noise * 0.5f * Mathf.Exp(-t * 160f);

        // A whine rising from 200 to 1300 Hz.
        static float Charge(float t, float noise)
        {
            float part = t / ChargeSeconds;
            float phase = 2f * Mathf.PI * (200f * t + 550f * t * t / ChargeSeconds);
            return (Mathf.Sin(phase) * 0.5f + Mathf.Sin(phase * 2f) * 0.15f + noise * 0.04f) * part;
        }

        static float Blast(float t, float noise) =>
            noise * 0.55f * Mathf.Exp(-t * 7f) + Tone(70f - t * 30f, t) * 0.8f * Mathf.Exp(-t * 5f) +
            Tone(1500f - t * 1400f, t) * 0.25f * Mathf.Exp(-t * 9f);

        void OnDestroy()
        {
            Destroy(red);
            Destroy(gold);
            Destroy(steel);
            Destroy(shine);
            Destroy(flare);
            Destroy(streak);
            foreach (var hand in worn) if (hand != null) Destroy(hand.glowLook);
        }
    }
}
