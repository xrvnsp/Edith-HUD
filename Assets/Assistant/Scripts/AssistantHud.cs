using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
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
        [Tooltip("Shown after the white flash of a finger snap.")]
        [SerializeField] string finale = "Love you 3000";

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
        TextMeshPro title, under, clock, status;

        // The three experiences the wearer picks between with the icon buttons.
        enum Mode { None, IronMan, Strange, Web }
        Mode mode;
        MysticPortal portal;
        float menuHold;
        const float MenuHoldSeconds = 1f;
        readonly WebShooter[] shooters = new WebShooter[2];
        readonly CastingTrail[] trails = new CastingTrail[2];
        Material streak, webFabric;
        AudioClip thwip;
        static readonly Color IronColour = new Color(0.75f, 0.2f, 0.12f, 0.85f);
        static readonly Color StrangeColour = new Color(0.8f, 0.4f, 0.08f, 0.85f);
        const float PortalAhead = 2f;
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
        Coroutine greetingRun, finaleRun;
        Transform flash, finaleGroup;
        Material flashLook;
        TextMeshPro finaleText;
        AudioClip snapClick, snapBoom;

        void Awake()
        {
            material = new Material(shader);
            if (hands != null)
            {
                // Bridge a single missed camera reading, then hide the stale pose.
                hands.SetDropoutTolerance(0.05f, 0.025f);
                hands.HideUntrackedHands = true;
            }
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
            BuildPortal();
            streak = Glow.Material(Glow.Streak);
            webFabric = new Material(Resources.Load<Shader>("WebGlove"));
            for (int i = 0; i < 2; i++)
            {
                shooters[i] = new WebShooter(transform, streak, webFabric, (HandSide)i);
                trails[i] = new CastingTrail(transform, streak);
            }
            thwip = Clip("Web shot", 0.32f, (t, n) =>
                (0.65f * n + 0.35f * Mathf.Sin(6.283f * (900f - 2500f * t) * t)) * Mathf.Exp(-15f * t));
            BuildView();
            for (int hand = 0; hand < 2; hand++)
                for (int tip = 0; tip < 2; tip++)
                {
                    tips[hand, tip] = Circle(Group($"Fingertip {hand} {tip}", transform), 0.011f, 0f, 360f, 0.0022f, Cyan);
                    tips[hand, tip].transform.parent.gameObject.SetActive(true);
                    tips[hand, tip].gameObject.SetActive(false);
                }
            BuildFinale();
            room.gameObject.SetActive(false);
            view.gameObject.SetActive(false);
        }

        void OnEnable()
        {
            if (suit != null) suit.Snapped += OnSnap;
        }

        void OnDisable()
        {
            if (suit != null) suit.Snapped -= OnSnap;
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
            under.text = subtitle.ToUpperInvariant();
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
            // The wearer chooses: nothing is put on or opened until a button is pressed.
            greetingRun = null;
            under.text = "CHOOSE YOUR EXPERIENCE";
        }

        void Choose(Mode wanted)
        {
            if (finaleRun != null) return;
            if (greetingRun != null)
            {
                StopCoroutine(greetingRun);
                greetingRun = null;
                DrawArcs(1f);
                title.maxVisibleCharacters = greeting.Length;
                under.alpha = 1f;
                under.text = "CHOOSE YOUR EXPERIENCE";
                dock.gameObject.SetActive(true);
            }

            voice.Stop();
            mode = mode == wanted ? Mode.None : wanted;
            dragging = -1;
            menuHold = 0f;
            Array.Clear(pinching, 0, pinching.Length);
            foreach (var tip in tips) tip.gameObject.SetActive(false);
            foreach (var shooter in shooters) shooter.Hide();
            foreach (var trail in trails) trail.Clear();
            portal.ResetCasting();
            bool menu = mode == Mode.None;
            if (menu) Place();
            room.gameObject.SetActive(menu);
            view.gameObject.SetActive(menu);
            if (suit != null)
            {
                if (mode == Mode.IronMan && !suit.Worn) suit.SuitUp();
                else if (mode != Mode.IronMan && suit.Worn) suit.TakeOff();
            }
            hands.ShowHandMeshes(mode != Mode.Web && mode != Mode.IronMan);
        }

        // The gateway opens in front of the wearer's eyes, level with them, out of arm's reach.
        void OpenPortal()
        {
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            forward = forward.sqrMagnitude < 1e-4f ? Vector3.forward : forward.normalized;
            portal.Open(head.position + forward * PortalAhead, Quaternion.LookRotation(forward, Vector3.up));
        }

        void Update()
        {
            if (!placed || finaleRun != null) return;
            WatchHands();
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.digit1Key.wasPressedThisFrame) Choose(Mode.IronMan);
                else if (keys.digit2Key.wasPressedThisFrame) Choose(Mode.Strange);
                else if (keys.digit3Key.wasPressedThisFrame) Choose(Mode.Web);
                if (mode == Mode.IronMan && suit != null && keys.nKey.wasPressedThisFrame) suit.Snap();
                if (mode == Mode.Strange && portal.IsOpen && keys.wKey.wasPressedThisFrame) portal.NextWorld();
            }
            if (mode != Mode.None)
            {
                bool both = hands.HasLivePose(HandSide.Left) && hands.HasLivePose(HandSide.Right) &&
                    hands.IsPinching(HandSide.Left) && hands.IsPinching(HandSide.Right);
                menuHold = both ? menuHold + Time.deltaTime : 0f;
                if (menuHold >= MenuHoldSeconds) Choose(Mode.None);
                return;
            }
            foreach (var (ring, speed) in spinning) ring.Rotate(0f, 0f, speed * Time.deltaTime, Space.Self);
            Fingertips();
            Carry();
            KeepInReach();
            UpdateStatus();
        }

        void HandEffects()
        {
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                if (mode == Mode.Web)
                {
                    if (!hands.HasLivePose(side)) shooters[i].LoseTracking();
                    else if (shooters[i].Tick(((IHandRoots)tracking).HandRoot(i), Time.deltaTime))
                        voice.PlayOneShot(thwip, 0.7f);
                }
                else if (mode == Mode.Strange)
                {
                    if (!hands.TryGetIndexTip(side, out Vector3 tip)) trails[i].Clear();
                    else if (trails[i].Trace(tip, head.rotation))
                    {
                        if (portal.IsOpen) portal.NextWorld();
                        else OpenPortal();
                        foreach (var trail in trails) trail.Clear();
                        break;
                    }
                }
            }
        }

        // After the head has moved this frame.
        void LateUpdate()
        {
            if (!placed) return;
            HandEffects();
            viewForward = Vector3.Slerp(viewForward, head.forward, 1f - Mathf.Exp(-6f * Time.deltaTime)).normalized;
            view.SetPositionAndRotation(head.position + viewForward * FollowDistance,
                Quaternion.LookRotation(viewForward, Vector3.up));
            // The flash fills the view whichever way the head turns; the words stay where the snap happened.
            flash.SetPositionAndRotation(head.position + head.forward * 0.3f, head.rotation);
            if (finaleRun == null || !finaleGroup.gameObject.activeSelf) finaleGroup.SetPositionAndRotation(
                head.position + viewForward * 1.2f, Quaternion.LookRotation(viewForward, Vector3.up));
        }

        // ------------------------------------------------------------------ the snap

        void OnSnap(Vector3 at)
        {
            if (!placed || mode != Mode.IronMan || finaleRun != null) return;
            finaleRun = StartCoroutine(Finale());
        }

        // A snap: a click, a white-out that hides everything, then the closing words typed out as the white clears.
        IEnumerator Finale()
        {
            voice.PlayOneShot(snapClick, 1f);
            yield return new WaitForSeconds(0.12f);
            voice.PlayOneShot(snapBoom, 1f);

            bool hadRoom = room.gameObject.activeSelf, hadView = view.gameObject.activeSelf;
            finaleText.text = finale.ToUpperInvariant();
            finaleText.maxVisibleCharacters = 0;
            finaleText.alpha = 1f;

            flash.gameObject.SetActive(true);
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.15f)
            {
                SetFlash(t);
                yield return null;
            }
            SetFlash(1f);
            room.gameObject.SetActive(false);
            view.gameObject.SetActive(false);
            finaleGroup.gameObject.SetActive(true);
            yield return new WaitForSeconds(0.12f);

            int total = finaleText.text.Length;
            const float clear = 1.8f, perLetter = 0.09f;
            for (float t = 0f; t < clear; t += Time.deltaTime)
            {
                SetFlash(1f - Mathf.SmoothStep(0f, 1f, t / clear));
                finaleText.maxVisibleCharacters = Mathf.Min(total, Mathf.FloorToInt(t / perLetter));
                yield return null;
            }
            SetFlash(0f);
            flash.gameObject.SetActive(false);
            for (int i = finaleText.maxVisibleCharacters; i <= total; i++)
            {
                finaleText.maxVisibleCharacters = i;
                yield return new WaitForSeconds(perLetter);
            }

            yield return new WaitForSeconds(4f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / 1.2f)
            {
                finaleText.alpha = 1f - t;
                yield return null;
            }
            finaleGroup.gameObject.SetActive(false);
            room.gameObject.SetActive(hadRoom);
            view.gameObject.SetActive(hadView);
            finaleRun = null;
        }

        // The flash adds light. It is held to part of full white: a whole view at full brightness is the most the glasses
        // can be asked to show, and the link to them has dropped during it.
        const float FlashPeak = 0.6f;
        void SetFlash(float strength) => flashLook.SetColor("_Tint", new Color(1f, 1f, 1f, Mathf.Clamp01(strength) * FlashPeak));

        void BuildFinale()
        {
            flashLook = Glow.Material(Texture2D.whiteTexture, true);
            flash = new GameObject("White flash", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            flash.SetParent(transform, false);
            flash.localScale = Vector3.one * 4f;
            flash.GetComponent<MeshFilter>().sharedMesh = Glow.Square();
            flash.GetComponent<MeshRenderer>().sharedMaterial = flashLook;
            flash.gameObject.SetActive(false);

            finaleGroup = Group("Finale", transform);
            finaleText = Words(finaleGroup, "Words", Vector3.zero, 0.75f, TextAlignmentOptions.Center);
            finaleText.fontStyle = FontStyles.Bold;
            finaleText.characterSpacing = 14f;
            finaleText.color = Color.white;
            finaleGroup.gameObject.SetActive(false);

            snapClick = Clip("Snap", 0.14f, (t, n) => n * 0.9f * Mathf.Exp(-t * 420f) +
                Mathf.Sin(2f * Mathf.PI * 2300f * t) * 0.45f * Mathf.Exp(-t * 260f));
            snapBoom = Clip("Boom", 2.2f, (t, n) =>
                Mathf.Sin(2f * Mathf.PI * (46f - t * 8f) * t) * 0.9f * Mathf.Exp(-t * 1.9f) +
                n * 0.35f * Mathf.Exp(-t * 3.2f) +
                (Mathf.Sin(2f * Mathf.PI * 880f * t) + Mathf.Sin(2f * Mathf.PI * 1320f * t) * 0.7f +
                 Mathf.Sin(2f * Mathf.PI * 1760f * t) * 0.5f) * 0.1f * Mathf.Min(t * 3f, 1f) * Mathf.Exp(-t * 1.4f));
        }

        static AudioClip Clip(string name, float seconds, Func<float, float, float> wave)
        {
            const int rate = 44100;
            var samples = new float[Mathf.CeilToInt(seconds * rate)];
            var random = new System.Random(11);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = Mathf.Clamp(wave((float)i / rate, (float)random.NextDouble() * 2f - 1f), -1f, 1f);
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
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

        // Writes a line to the log whenever a hand is lost or found again, with how its palm faced and where it was the
        // last time it was seen: the glasses' tracker loses some hand poses more than others, and this shows which.
        readonly bool[] seenBefore = new bool[2];
        readonly string[] lastSeen = new string[2] { "", "" };

        void WatchHands()
        {
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                bool seen = hands.IsValid(side);
                if (seen && portal.PalmFrame(side, out Vector3 palm, out Vector3 normal, out _))
                {
                    Vector3 away = palm - head.position;
                    lastSeen[i] = $"palm {(Vector3.Dot(normal, away.normalized) > 0f ? "AWAY from" : "toward")} the face " +
                                  $"({Vector3.Dot(normal, away.normalized):0.00}), {away.magnitude:0.00} m, {Vector3.Angle(head.forward, away):0} deg off-centre";
                }
                if (seen == seenBefore[i]) continue;
                seenBefore[i] = seen;
                Debug.Log($"[Hands] {side} {(seen ? "found" : "LOST")}. Last seen: {lastSeen[i]}");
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
            bool position = device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trackingState, out UnityEngine.XR.InputTrackingState state) &&
                            (state & UnityEngine.XR.InputTrackingState.Position) != 0;
            bool left = hands.TryGetIndexTip(HandSide.Left, out _), right = hands.TryGetIndexTip(HandSide.Right, out _);
            string seen = left && right ? "BOTH" : left ? "LEFT" : right ? "RIGHT" : "NONE";
            status.text = $"HEAD {(position ? "6DoF" : "<color=#FFA633>3DoF</color>")}\nHANDS {seen}" +
                          (portal.IsOpen ? $"\nWORLD {portal.WorldName}" : "");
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
            var small = new Vector2(0.08f, 0.05f);
            Button("Replay", new Vector3(-0.175f, 0f, 0f), small, new Color(0.1f, 0.55f, 0.75f, 0.85f), Replay);
            Button("Quit", new Vector3(0.175f, 0f, 0f), small, new Color(0.75f, 0.2f, 0.2f, 0.85f), Application.Quit);

            // The three experiences, each with a picture to tell it by.
            var tall = new Vector2(0.095f, 0.08f);
            IconButton("Iron Man", new Vector3(-0.06f, 0f, 0f), tall, IronColour, () => Choose(Mode.IronMan), DrawHelmet);
            IconButton("Dr Strange", new Vector3(0.06f, 0f, 0f), tall, StrangeColour, () => Choose(Mode.Strange), DrawSeal);
            IconButton("Web", new Vector3(0f, 0.1f, 0f), tall, new Color(0.14f, 0.34f, 0.8f, 0.85f), () => Choose(Mode.Web), DrawWeb);
            if (suit != null) suit.KeepClearOf = dock;

            var bar = Group("Handle", dock);
            bar.localPosition = HandleAt;
            handle = Line(bar, 0.009f, Soft);
            handle.positionCount = 2;
            handle.SetPosition(0, new Vector3(-0.07f, 0f, 0f));
            handle.SetPosition(1, new Vector3(0.07f, 0f, 0f));
        }

        TextMeshPro Button(string label, Vector3 at, Vector2 size, Color colour, Action pressed)
        {
            var (_, words) = IconButton(label, at, size, colour, pressed, null);
            return words;
        }

        // A poke button with words on it, and a picture above them when it has one.
        (PokeButton button, TextMeshPro words) IconButton(string label, Vector3 at, Vector2 size, Color colour, Action pressed, Action<Transform> picture)
        {
            var root = Group(label, dock);
            root.localPosition = at;
            var cap = Group("Cap", root);
            var plate = Group("Plate", cap);
            plate.gameObject.AddComponent<MeshFilter>().sharedMesh = Plate(size);
            var renderer = plate.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;

            float labelAt = 0f, labelSize = 0.2f;
            if (picture != null)
            {
                var drawing = Group("Picture", cap);
                drawing.localPosition = new Vector3(0f, size.y * 0.5f - 0.032f, -0.002f);
                picture(drawing);
                labelAt = -size.y * 0.5f + 0.014f;
                labelSize = 0.12f;
            }
            var words = Words(cap, "Label", new Vector3(0f, labelAt, -0.002f), labelSize, TextAlignmentOptions.Center);
            words.text = label;

            var button = root.gameObject.AddComponent<PokeButton>();
            button.Configure(cap, renderer, colour, size);
            button.Init(hands);
            button.Pressed += pressed;
            return (button, words);
        }

        void DrawWeb(Transform on)
        {
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI / 4f;
                Vector2 v = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.022f;
                Poly(on, 0.0012f, Color.white, false, -v, v);
            }
            Poly(on, 0.0013f, Cyan, true, Ring(0.018f, 8));
            Poly(on, 0.0013f, Cyan, true, Ring(0.009f, 8));
        }

        // A faceplate: a helmet seen from the front with two slanted eye slits.
        void DrawHelmet(Transform on)
        {
            Color gold = new Color(1f, 0.82f, 0.4f, 1f);
            Poly(on, 0.0016f, gold, true, new Vector2(-0.017f, 0.02f), new Vector2(0.017f, 0.02f), new Vector2(0.022f, 0.008f),
                new Vector2(0.02f, -0.008f), new Vector2(0.011f, -0.02f), new Vector2(-0.011f, -0.02f), new Vector2(-0.02f, -0.008f),
                new Vector2(-0.022f, 0.008f));
            Poly(on, 0.0016f, Color.white, true, new Vector2(-0.018f, 0.006f), new Vector2(-0.004f, 0.002f), new Vector2(-0.006f, -0.003f),
                new Vector2(-0.016f, -0.001f));
            Poly(on, 0.0016f, Color.white, true, new Vector2(0.018f, 0.006f), new Vector2(0.004f, 0.002f), new Vector2(0.006f, -0.003f),
                new Vector2(0.016f, -0.001f));
            Poly(on, 0.0012f, gold, false, new Vector2(0f, 0.02f), new Vector2(0f, 0.01f));
            Poly(on, 0.0012f, gold, false, new Vector2(-0.007f, -0.012f), new Vector2(0.007f, -0.012f));
        }

        // A seal: rings with an eight-pointed star inside, the kind of picture a spell is drawn from.
        void DrawSeal(Transform on)
        {
            Color fire = new Color(1f, 0.93f, 0.75f, 1f);
            Poly(on, 0.0016f, fire, true, Ring(0.022f, 40));
            Poly(on, 0.0012f, Color.white, true, Ring(0.0165f, 32));
            var corners = new Vector2[8];
            for (int k = 0; k < 8; k++)
            {
                float a = (k * 3 % 8) * Mathf.PI / 4f + Mathf.PI / 8f;
                corners[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.0165f;
            }
            Poly(on, 0.0012f, fire, true, corners);
            Poly(on, 0.0012f, Color.white, true, Ring(0.005f, 16));
        }

        static Vector2[] Ring(float radius, int steps)
        {
            var points = new Vector2[steps];
            for (int i = 0; i < steps; i++)
            {
                float a = i * 2f * Mathf.PI / steps;
                points[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
            }
            return points;
        }

        void Poly(Transform parent, float width, Color colour, bool close, params Vector2[] points)
        {
            var line = Line(Group("Line", parent), width, colour);
            line.loop = close;
            line.positionCount = points.Length;
            for (int i = 0; i < points.Length; i++) line.SetPosition(i, points[i]);
        }

        void BuildPortal()
        {
            var made = Group("Mystic portal", transform);
            portal = made.gameObject.AddComponent<MysticPortal>();
            portal.Init(hands, head);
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
            if (webFabric != null) Destroy(webFabric);
            if (streak != null) Destroy(streak);
            if (thwip != null) Destroy(thwip);
            if (material != null) Destroy(material);
            if (flashLook != null) Destroy(flashLook);
        }
    }
}
