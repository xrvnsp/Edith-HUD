using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

namespace SuryaMR
{
    /// <summary>
    /// An assistant-style display that greets the wearer. It has two layers, all built here in code:
    ///
    /// * the greeting and its buttons stand still in the room (walk around them; pinch the bar under the
    ///   buttons to carry them somewhere else);
    /// * the corner marks, clock and tracking status stay in view, following the head gently.
    ///
    /// Rings mark the thumb and index fingertips so that the hand tracking can be seen working.
    /// </summary>
    public sealed class AssistantHud : MonoBehaviour
    {
        [Tooltip("What provides the hands: any component that implements IHandRoots.")]
        [SerializeField] MonoBehaviour tracking;
        [SerializeField] TrackedHandPoseProvider hands;
        [SerializeField] Transform head;
        [SerializeField] Shader shader;
        [SerializeField] AudioClip greetingVoice;
        [Tooltip("The gauntlets, put on once the greeting is over.")]
        [SerializeField] ArmourSuit suit;
        [SerializeField] string greeting = "Hello SP";
        [SerializeField] string subtitle = "All systems online";

        static readonly Color Cyan = new Color(0.25f, 0.85f, 1f, 1f);
        static readonly Color Soft = new Color(0.25f, 0.85f, 1f, 0.45f);
        static readonly Color Amber = new Color(1f, 0.65f, 0.2f, 1f);

        // Where the buttons stand from the head when placed, and the greeting from the buttons.
        const float DockAhead = 0.5f, DockBelow = 0.18f;
        static readonly Vector3 GreetingFromDock = new Vector3(0f, DockBelow, 1.1f);
        static readonly Vector3 HandleAt = new Vector3(0f, -0.058f, 0f);
        const float FollowDistance = 1.5f;
        const float PinchClose = 0.025f, PinchOpen = 0.04f;

        Material material;
        AudioSource voice;
        Transform room, panel, dock, view;
        TextMeshPro title, under, clock, status, suitLabel;
        bool suitCalled;
        readonly List<(Transform ring, float speed)> spinning = new List<(Transform, float)>();
        readonly List<(LineRenderer line, float radius, float from, float sweep)> arcs =
            new List<(LineRenderer, float, float, float)>();
        LineRenderer handle;
        readonly LineRenderer[,] tips = new LineRenderer[2, 2];
        readonly bool[] pinching = new bool[2];
        int dragging = -1;
        Vector3 grabbedAt, viewForward = Vector3.forward;
        float awaySince = -1f;
        bool placed;
        Coroutine greetingRun;

        void Awake()
        {
            material = new Material(shader);
            voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0f;

            room = Group("Room", transform);
            panel = Group("Greeting", room);
            panel.localPosition = GreetingFromDock;
            dock = Group("Buttons", room);
            view = Group("View", transform);
            BuildGreeting();
            BuildButtons();
            BuildView();
            for (int hand = 0; hand < 2; hand++)
                for (int tip = 0; tip < 2; tip++)
                {
                    tips[hand, tip] = Circle(Group($"Fingertip {hand} {tip}", transform), 0.011f, 0f, 360f, 0.0022f, Cyan);
                    tips[hand, tip].transform.parent.gameObject.SetActive(true);
                    tips[hand, tip].gameObject.SetActive(false);
                }
            room.gameObject.SetActive(false);
            view.gameObject.SetActive(false);
        }

        IEnumerator Start()
        {
            var roots = tracking as IHandRoots;
            if (roots == null || hands == null || head == null)
            {
                Debug.LogError("[AssistantHud] Tracking, hands and head must be set.", this);
                yield break;
            }

            while (roots.HandRoot(0) == null || roots.HandRoot(1) == null) yield return null;
            Transform left = roots.HandRoot(0), right = roots.HandRoot(1);
            hands.AutoWireAnchors(left, roots.TrackingState(0), left, right, roots.TrackingState(1), right);

            // The head pose is not valid for the first moments.
            while (!HeadReady()) yield return null;
            yield return new WaitForSeconds(0.8f);
            Replay();
        }

        bool HeadReady() => HeadPresence.IsTracked() && (Application.isEditor || head.localPosition.sqrMagnitude > 1e-6f);

        void Replay()
        {
            Place();
            if (greetingRun != null) StopCoroutine(greetingRun);
            greetingRun = StartCoroutine(Greet());
        }

        // Stands the panel in front of where the wearer is looking now, level with the floor.
        void Place()
        {
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            forward = forward.sqrMagnitude < 1e-4f ? Vector3.forward : forward.normalized;
            room.SetPositionAndRotation(head.position + forward * DockAhead + Vector3.down * DockBelow,
                Quaternion.LookRotation(forward, Vector3.up));
            viewForward = head.forward;
            placed = true;
            awaySince = -1f;
        }

        IEnumerator Greet()
        {
            room.gameObject.SetActive(true);
            dock.gameObject.SetActive(false);
            view.gameObject.SetActive(false);
            title.maxVisibleCharacters = 0;
            under.alpha = 0f;

            // The rings draw themselves.
            for (float t = 0f; t < 1f; t += Time.deltaTime / 1.2f)
            {
                DrawArcs(Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }
            DrawArcs(1f);

            if (greetingVoice != null) voice.PlayOneShot(greetingVoice);
            for (int i = 1; i <= greeting.Length; i++)
            {
                title.maxVisibleCharacters = i;
                yield return new WaitForSeconds(0.09f);
            }
            view.gameObject.SetActive(true);
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.8f)
            {
                under.alpha = t;
                yield return null;
            }
            under.alpha = 1f;
            dock.gameObject.SetActive(true);
            // Only the first time: afterwards the button decides.
            if (!suitCalled) ToggleSuit();
            greetingRun = null;
        }

        void ToggleSuit()
        {
            if (suit == null) return;
            suitCalled = true;
            if (suit.Worn) suit.TakeOff();
            else suit.SuitUp();
            suitLabel.text = suit.Worn ? "Suit off" : "Suit up";
        }

        void Update()
        {
            if (!placed) return;
            foreach (var (ring, speed) in spinning) ring.Rotate(0f, 0f, speed * Time.deltaTime, Space.Self);
            Fingertips();
            Carry();
            KeepInReach();
            UpdateStatus();
        }

        // After the head has moved this frame.
        void LateUpdate()
        {
            if (!placed) return;
            viewForward = Vector3.Slerp(viewForward, head.forward, 1f - Mathf.Exp(-6f * Time.deltaTime)).normalized;
            view.SetPositionAndRotation(head.position + viewForward * FollowDistance,
                Quaternion.LookRotation(viewForward, Vector3.up));
        }

        void Fingertips()
        {
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                bool seen = hands.TryGetIndexTip(side, out Vector3 index) & hands.TryGetThumbTip(side, out Vector3 thumb);
                if (!seen)
                {
                    pinching[i] = false;
                    tips[i, 0].gameObject.SetActive(false);
                    tips[i, 1].gameObject.SetActive(false);
                    continue;
                }

                bool was = pinching[i];
                float gap = Vector3.Distance(index, thumb);
                pinching[i] = gap < (was ? PinchOpen : PinchClose);
                for (int tip = 0; tip < 2; tip++)
                {
                    var ring = tips[i, tip];
                    ring.gameObject.SetActive(suit == null || !suit.Worn); // the gauntlet covers the tips
                    Vector3 at = tip == 0 ? index : thumb;
                    ring.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head.position, Vector3.up));
                    ring.startColor = ring.endColor = pinching[i] ? Amber : Cyan;
                }

                // Only a pinch that starts on the bar picks it up.
                if (!was && pinching[i] && dragging < 0 && dock.gameObject.activeInHierarchy)
                {
                    Vector3 point = Vector3.Lerp(index, thumb, 0.5f);
                    Vector3 local = room.InverseTransformPoint(point) - HandleAt;
                    if (Mathf.Abs(local.x) < 0.11f && Mathf.Abs(local.y) < 0.035f && Mathf.Abs(local.z) < 0.07f)
                    {
                        dragging = i;
                        grabbedAt = room.InverseTransformPoint(point);
                    }
                }
            }
        }

        void Carry()
        {
            Color colour = Soft;
            if (dragging >= 0)
            {
                var side = (HandSide)dragging;
                if (!pinching[dragging] || !hands.TryGetPinchPoint(side, out Vector3 point)) dragging = -1;
                else
                {
                    colour = Amber;
                    Vector3 forward = Vector3.ProjectOnPlane(point - head.position, Vector3.up);
                    Quaternion facing = forward.sqrMagnitude < 1e-4f
                        ? room.rotation : Quaternion.LookRotation(forward.normalized, Vector3.up);
                    room.SetPositionAndRotation(point - facing * grabbedAt, facing);
                }
            }
            handle.startColor = handle.endColor = colour;
        }

        // Left far behind, the panel comes back in front, as its buttons could not be reached to call it.
        void KeepInReach()
        {
            Vector3 away = head.position - room.position;
            away.y = 0f;
            if (away.magnitude < 2.5f || dragging >= 0) { awaySince = -1f; return; }
            if (awaySince < 0f) awaySince = Time.time;
            else if (Time.time - awaySince > 3f) Place();
        }

        void UpdateStatus()
        {
            if (!view.gameObject.activeSelf) return;
            var now = DateTime.Now;
            clock.text = $"{now:HH:mm:ss}\n<size=70%>{now:ddd dd MMM}";

            var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            bool position = device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
                            (state & InputTrackingState.Position) != 0;
            bool left = hands.TryGetIndexTip(HandSide.Left, out _), right = hands.TryGetIndexTip(HandSide.Right, out _);
            string seen = left && right ? "BOTH" : left ? "LEFT" : right ? "RIGHT" : "NONE";
            status.text = $"HEAD {(position ? "6DoF" : "<color=#FFA633>3DoF</color>")}\nHANDS {seen}";
        }

        // ------------------------------------------------------------------ building

        void BuildGreeting()
        {
            Ring(0.30f, 0f, 250f, 0.004f, Cyan, 14f);
            Ring(0.265f, 150f, 130f, 0.012f, Soft, -22f);
            Ring(0.335f, 40f, 70f, 0.0025f, Soft, 9f);
            Ring(0.335f, 220f, 70f, 0.0025f, Soft, 9f);

            title = Words(panel, "Title", new Vector3(0f, 0.025f, 0f), 1.25f, TextAlignmentOptions.Center);
            title.text = greeting;
            title.fontStyle = FontStyles.Bold;
            under = Words(panel, "Subtitle", new Vector3(0f, -0.075f, 0f), 0.42f, TextAlignmentOptions.Center);
            under.text = subtitle.ToUpperInvariant();
            under.characterSpacing = 8f;
            under.color = Cyan;
        }

        void BuildButtons()
        {
            Button("Replay", new Vector3(-0.115f, 0f, 0f), new Color(0.1f, 0.55f, 0.75f, 0.85f), Replay);
            suitLabel = Button("Suit up", Vector3.zero, new Color(0.7f, 0.45f, 0.1f, 0.85f), ToggleSuit);
            Button("Quit", new Vector3(0.115f, 0f, 0f), new Color(0.75f, 0.2f, 0.2f, 0.85f), Application.Quit);
            if (suit != null) suit.KeepClearOf = dock;

            var bar = Group("Handle", dock);
            bar.localPosition = HandleAt;
            handle = Line(bar, 0.009f, Soft);
            handle.positionCount = 2;
            handle.SetPosition(0, new Vector3(-0.07f, 0f, 0f));
            handle.SetPosition(1, new Vector3(0.07f, 0f, 0f));
        }

        TextMeshPro Button(string label, Vector3 at, Color colour, Action pressed)
        {
            var size = new Vector2(0.1f, 0.05f);
            var root = Group(label, dock);
            root.localPosition = at;
            var cap = Group("Cap", root);
            var plate = Group("Plate", cap);
            plate.gameObject.AddComponent<MeshFilter>().sharedMesh = Plate(size);
            var renderer = plate.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;

            var words = Words(cap, "Label", new Vector3(0f, 0f, -0.002f), 0.2f, TextAlignmentOptions.Center);
            words.text = label;

            var button = root.gameObject.AddComponent<PokeButton>();
            button.Configure(cap, renderer, colour, size);
            button.Init(hands);
            button.Pressed += pressed;
            return words;
        }

        void BuildView()
        {
            const float x = 0.5f, y = 0.27f, arm = 0.07f;
            foreach (var (sx, sy) in new[] { (-1f, 1f), (1f, 1f), (-1f, -1f), (1f, -1f) })
            {
                var corner = Line(Group("Corner", view), 0.0035f, Soft);
                corner.positionCount = 3;
                corner.SetPosition(0, new Vector3(sx * (x - arm), sy * y, 0f));
                corner.SetPosition(1, new Vector3(sx * x, sy * y, 0f));
                corner.SetPosition(2, new Vector3(sx * x, sy * (y - arm), 0f));
            }

            clock = Words(view, "Clock", new Vector3(-0.33f, 0.21f, 0f), 0.3f, TextAlignmentOptions.TopLeft);
            status = Words(view, "Status", new Vector3(0.33f, 0.21f, 0f), 0.24f, TextAlignmentOptions.TopRight);
            clock.color = status.color = Cyan;
        }

        static Transform Group(string name, Transform parent)
        {
            var made = new GameObject(name).transform;
            made.SetParent(parent, false);
            return made;
        }

        static TextMeshPro Words(Transform parent, string name, Vector3 at, float size, TextAlignmentOptions align)
        {
            var text = Group(name, parent).gameObject.AddComponent<TextMeshPro>();
            var area = text.rectTransform;
            area.sizeDelta = new Vector2(0.3f, 0.12f);
            area.localPosition = at;
            text.fontSize = size;
            text.alignment = align;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        LineRenderer Line(Transform on, float width, Color colour)
        {
            var line = on.gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.startColor = line.endColor = colour;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        // An arc on a child of its own, so it can be turned and drawn.
        LineRenderer Circle(Transform parent, float radius, float from, float sweep, float width, Color colour)
        {
            var line = Line(Group("Arc", parent), width, colour);
            Draw(line, radius, from, sweep);
            return line;
        }

        void Ring(float radius, float from, float sweep, float width, Color colour, float speed)
        {
            var line = Circle(panel, radius, from, sweep, width, colour);
            arcs.Add((line, radius, from, sweep));
            spinning.Add((line.transform, speed));
        }

        void DrawArcs(float part)
        {
            foreach (var (line, radius, from, sweep) in arcs) Draw(line, radius, from, sweep * part);
        }

        static void Draw(LineRenderer line, float radius, float from, float sweep)
        {
            const int steps = 64;
            line.positionCount = steps + 1;
            for (int i = 0; i <= steps; i++)
            {
                float angle = (from + sweep * i / steps) * Mathf.Deg2Rad;
                line.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f));
            }
        }

        static Mesh Plate(Vector2 size)
        {
            float w = size.x * 0.5f, h = size.y * 0.5f;
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-w, -h), new Vector3(-w, h), new Vector3(w, h), new Vector3(w, -h) },
                colors = new[] { Color.white, Color.white, Color.white, Color.white },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
