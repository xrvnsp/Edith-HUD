using System;
using System.Reflection;
using UnityEngine;

namespace SuryaMR
{
    public enum HandSide { Left = 0, Right = 1 }

    /// <summary>
    /// Supplies raw and smoothed left/right hand poses from tracked hand transforms.
    /// Works with any rig: point each anchor at the transform hand tracking drives
    /// (e.g. the OVRHand object under LeftHandAnchor/RightHandAnchor). If a tracking-state
    /// component is assigned, its bool "IsTracked" property or field decides validity
    /// (OVRHand exposes one), so no hard dependency on the Meta SDK is needed.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class TrackedHandPoseProvider : MonoBehaviour
    {
        [Serializable]
        public class HandSource
        {
            [Tooltip("Transform driven by hand tracking (wrist/palm anchor).")]
            public Transform anchor;

            [Tooltip("Optional component with a bool 'IsTracked' property or field, e.g. OVRHand. " +
                     "Empty = the anchor counts as tracked while it is active in the hierarchy.")]
            public Component trackingState;

            [Tooltip("Optional root of the tracked hand skeleton (e.g. the OVRHand object). When its joints " +
                     "are found, the pose comes from the joints and matches the guide model exactly; " +
                     "otherwise the anchor transform is used.")]
            public Transform skeletonRoot;

            [Tooltip("Offset in the hand's local space.")]
            public Vector3 positionOffset;

            [Tooltip("Extra rotation on the tracked pose. Normally zero when Skeleton Root is set; " +
                     "only needed for the anchor fallback.")]
            public Vector3 rotationOffsetEuler;

            [NonSerialized] public HandFrame.Joints joints;
            [NonSerialized] public float nextJointSearch;
            [NonSerialized] public Func<bool> isTrackedGetter;
            [NonSerialized] public bool trackedLastFrame;
            [NonSerialized] public float trackedSince;
            [NonSerialized] public float lastTrackedTime;
            [NonSerialized] public Pose raw;
            [NonSerialized] public Pose smoothed;
        }

        [SerializeField] HandSource left = new HandSource();
        [SerializeField] HandSource right = new HandSource();

        [Tooltip("Seconds a hand must be tracked continuously before it counts as valid. Filters flicker.")]
        [SerializeField, Min(0f)] float minStableTime = 0.2f;

        [Tooltip("A hand that drops out of tracking for less than this long (s) keeps its last pose and still " +
                 "counts as tracked. Camera hand tracking loses the hand briefly when it turns, e.g. with the " +
                 "back of the hand to the cameras, and a poke should not be lost with it.")]
        [SerializeField, Min(0f)] float lostGrace = 0.3f;

        [Tooltip("Exponential smoothing rate (per second) for the smoothed pose used while merging.")]
        [SerializeField, Range(1f, 40f)] float positionSmoothing = 12f;
        [SerializeField, Range(1f, 40f)] float rotationSmoothing = 12f;

        [Tooltip("Hide the tracked hands' own meshes so only the guide hands are visible. " +
                 "Tracking is not affected.")]
        [SerializeField] bool hideTrackedHandMeshes = true;

        [Tooltip("Materials for the user's own hand mesh (e.g. fill + outline) so it looks different from the " +
                 "guide hands. Empty = keep Meta's material.")]
        [SerializeField] Material[] trackedHandMaterials;

        /// <summary>
        /// Show the user's own hand meshes even though Hide Tracked Hand Meshes is on, e.g. while the user
        /// reaches for a button.
        /// </summary>
        public bool RevealHands { get; set; }

        [Header("User hand outline")]
        [Tooltip("Keep the user's outlined hands visible all the time, not only near the buttons.")]
        [SerializeField] bool alwaysShowHands = true;
        [Tooltip("Outline colour while the hand is away from the guide hand...")]
        [SerializeField] Color mismatchColor = new Color(1f, 0.62f, 0.15f, 1f);
        [Tooltip("...and when it matches the guide hand.")]
        [SerializeField] Color matchColor = new Color(0.2f, 1f, 0.3f, 1f);
        [Tooltip("Within this distance (m) the hand counts as fully matching; it fades out to Match Far.")]
        [SerializeField, Min(0.01f)] float matchNear = 0.08f;
        [SerializeField, Min(0.02f)] float matchFar = 0.30f;
        [Tooltip("Same for the hand rotation (degrees).")]
        [SerializeField, Range(1f, 90f)] float matchAngleNear = 30f;
        [SerializeField, Range(10f, 180f)] float matchAngleFar = 80f;
        [Tooltip("How fast the colour changes (higher = quicker).")]
        [SerializeField, Range(0.5f, 20f)] float colorSpeed = 4f;

        /// <summary>0 = far from the guide hand (orange), 1 = matching it (green).</summary>
        public float GetMatch(HandSide side) => match[(int)side];

        readonly System.Collections.Generic.List<Renderer> hiddenRenderers = new System.Collections.Generic.List<Renderer>();
        readonly System.Collections.Generic.List<HandSide> rendererSides = new System.Collections.Generic.List<HandSide>();
        readonly float[] match = new float[2];
        readonly bool[] meshFallback = new bool[2];
        MaterialPropertyBlock matchBlock;
        float nextHideScan;
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int OutlineColorId = Shader.PropertyToID("_OutlineColor");

        HandSource Get(HandSide side) => side == HandSide.Left ? left : right;

        public void AutoWireAnchors(Transform leftAnchor, Component leftTracking, Transform leftSkeleton,
                                     Transform rightAnchor, Component rightTracking, Transform rightSkeleton)
        {
            left.anchor = leftAnchor;
            left.trackingState = leftTracking;
            left.skeletonRoot = leftSkeleton;
            right.anchor = rightAnchor;
            right.trackingState = rightTracking;
            right.skeletonRoot = rightSkeleton;
            left.joints = right.joints = null;
            left.nextJointSearch = right.nextJointSearch = 0f;
            left.trackedLastFrame = right.trackedLastFrame = false;
            left.isTrackedGetter = BuildTrackedGetter(left.trackingState);
            right.isTrackedGetter = BuildTrackedGetter(right.trackingState);
            Debug.Log($"[TrackedHandPoseProvider] AutoWired: L anchor={leftAnchor?.name} tracking={leftTracking?.GetType().Name} | R anchor={rightAnchor?.name} tracking={rightTracking?.GetType().Name}");
        }

        /// <summary>Shows or hides the user's own hand meshes, e.g. while something else is worn over them.</summary>
        public void ShowHandMeshes(bool show) => alwaysShowHands = show;

        public void ForceHideHandMeshes()
        {
            hideTrackedHandMeshes = true;
            alwaysShowHands = false;
            RevealHands = false;
        }

        public bool ShowTrackedHandFallback(HandSide side, bool requested)
        {
            bool ready = false;
            if (requested && IsRawTracked(Get(side)))
            {
                for (int i = 0; i < hiddenRenderers.Count; i++)
                {
                    Renderer renderer = hiddenRenderers[i];
                    if (rendererSides[i] != side || renderer == null || !renderer.enabled ||
                        !renderer.gameObject.activeInHierarchy) continue;
                    if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh == null) continue;
                    ready = true;
                    break;
                }
            }

            meshFallback[(int)side] = ready;
            for (int i = 0; i < hiddenRenderers.Count; i++)
                if (rendererSides[i] == side && hiddenRenderers[i] != null)
                    hiddenRenderers[i].forceRenderingOff = ShouldHideMesh(side);
            return ready;
        }

        public bool HideUntrackedHands { get; set; }
        public bool HasLivePose(HandSide side) => IsValid(side) && IsRawTracked(Get(side));

        bool ShouldHideMesh(HandSide side) =>
            (HideUntrackedHands && !IsValid(side)) ||
            hideTrackedHandMeshes && !RevealHands && !alwaysShowHands && !meshFallback[(int)side];

        void LateUpdate()
        {
            // Hand meshes are created at runtime, so keep scanning for new renderers.
            if (Time.time >= nextHideScan)
            {
                nextHideScan = Time.time + 1f;
                CollectRenderers(left, HandSide.Left);
                CollectRenderers(right, HandSide.Right);
            }

            // forceRenderingOff stays set even if Meta's renderer script re-enables the component.
            bool customMaterials = trackedHandMaterials != null && trackedHandMaterials.Length > 0;
            for (int i = 0; i < hiddenRenderers.Count; i++)
            {
                var r = hiddenRenderers[i];
                if (r == null) continue;
                bool hide = ShouldHideMesh(rendererSides[i]);
                r.forceRenderingOff = hide;
                // Meta's renderer can swap the material back (e.g. system gesture), so re-apply each frame.
                if (customMaterials && r is SkinnedMeshRenderer && !SameMaterials(r.sharedMaterials, trackedHandMaterials))
                    r.sharedMaterials = trackedHandMaterials;
                if (customMaterials && !hide) TintRenderer(r, rendererSides[i]);
            }
        }

        void TintRenderer(Renderer r, HandSide side)
        {
            if (matchBlock == null) matchBlock = new MaterialPropertyBlock();
            Color c = Color.Lerp(mismatchColor, matchColor, match[(int)side]);
            r.GetPropertyBlock(matchBlock);
            matchBlock.SetColor(OutlineColorId, c);
            matchBlock.SetColor(RimColorId, new Color(c.r, c.g, c.b, 0.85f));
            r.SetPropertyBlock(matchBlock);
        }

        static bool SameMaterials(Material[] a, Material[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>World position of the index fingertip, when the hand is tracked and the joint exists.</summary>
        public bool TryGetIndexTip(HandSide side, out Vector3 tip)
        {
            var h = Get(side);
            tip = default;
            if (!IsValid(side) || h.joints == null || h.joints.indexTip == null) return false;
            tip = h.joints.indexTip.position;
            return true;
        }

        /// <summary>World position of the thumb tip, when the hand is tracked and the joint exists.</summary>
        public bool TryGetThumbTip(HandSide side, out Vector3 tip)
        {
            var h = Get(side);
            tip = default;
            if (!IsValid(side) || h.joints == null || h.joints.thumbTip == null) return false;
            tip = h.joints.thumbTip.position;
            return true;
        }

        /// <summary>True when index and thumb tips are within pinchThreshold of each other.</summary>
        public bool IsPinching(HandSide side, float pinchThreshold = 0.025f)
        {
            if (!TryGetIndexTip(side, out Vector3 idx)) return false;
            if (!TryGetThumbTip(side, out Vector3 tmb)) return false;
            return Vector3.Distance(idx, tmb) < pinchThreshold;
        }

        /// <summary>World position of the middle fingertip, when the hand is tracked and the joint exists.</summary>
        public bool TryGetMiddleTip(HandSide side, out Vector3 tip)
        {
            var h = Get(side);
            tip = default;
            if (!IsValid(side) || h.joints == null || h.joints.middleTip == null) return false;
            tip = h.joints.middleTip.position;
            return true;
        }

        /// <summary>
        /// Closed-hand grab: true when the middle and ring fingertips curl back toward the wrist.
        /// Separate close and open ratios keep the state from flickering at the threshold.
        /// </summary>
        public bool TryGetGrab(HandSide side, bool wasGrabbing, out Vector3 palm, out bool grabbing)
        {
            var h = Get(side);
            palm = default;
            grabbing = false;
            var j = h.joints;
            if (!IsValid(side) || j == null || !j.Complete || j.middleTip == null || j.ringTip == null) return false;

            Vector3 wrist = j.wrist.position;
            palm = j.palm != null ? j.palm.position : Vector3.Lerp(wrist, j.middle.position, 0.5f);
            float knuckle = Vector3.Distance(wrist, j.middle.position);
            if (knuckle < 1e-4f) return false;

            // An open finger reaches about twice the wrist-to-knuckle length; a fist about one.
            float curl = Mathf.Max(Vector3.Distance(wrist, j.middleTip.position),
                Vector3.Distance(wrist, j.ringTip.position)) / knuckle;
            grabbing = curl < (wasGrabbing ? 1.45f : 1.25f);
            return true;
        }

        /// <summary>Midpoint between index and thumb tips (the pinch point).</summary>
        public bool TryGetPinchPoint(HandSide side, out Vector3 point)
        {
            point = default;
            if (!TryGetIndexTip(side, out Vector3 idx)) return false;
            if (!TryGetThumbTip(side, out Vector3 tmb)) return false;
            point = Vector3.Lerp(idx, tmb, 0.5f);
            return true;
        }

        void CollectRenderers(HandSource h, HandSide side)
        {
            Transform root = h.skeletonRoot != null ? h.skeletonRoot : h.anchor;
            if (root == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != null && !hiddenRenderers.Contains(r)) { hiddenRenderers.Add(r); rendererSides.Add(side); }
        }

        void RestoreHiddenRenderers()
        {
            Array.Clear(meshFallback, 0, meshFallback.Length);
            if (hiddenRenderers.Count == 0) return;
            foreach (var r in hiddenRenderers)
                if (r != null) r.forceRenderingOff = false;
            hiddenRenderers.Clear();
            rendererSides.Clear();
        }

        void OnDisable() => RestoreHiddenRenderers();

        void Awake()
        {
            left.isTrackedGetter = BuildTrackedGetter(left.trackingState);
            right.isTrackedGetter = BuildTrackedGetter(right.trackingState);
        }

        void Update()
        {
            Tick(left, HandSide.Left);
            Tick(right, HandSide.Right);
        }

        void Tick(HandSource h, HandSide side)
        {
            bool tracked = IsRawTracked(h);
            if (!tracked)
            {
                // A short dropout keeps the last pose, and the hand stays valid.
                if (h.trackedLastFrame && Time.time - h.lastTrackedTime <= lostGrace) return;
                h.trackedLastFrame = false;
                return;
            }
            h.lastTrackedTime = Time.time;

            Pose basePose = new Pose(h.anchor.position, h.anchor.rotation);
            if (h.skeletonRoot != null)
            {
                // Skeleton bones are created at runtime, so keep looking until they exist.
                if ((h.joints == null || !h.joints.Complete || h.joints.indexTip == null || h.joints.thumbTip == null) && Time.time >= h.nextJointSearch)
                {
                    h.joints = HandFrame.Find(h.skeletonRoot);
                    h.nextJointSearch = Time.time + 1f;
                }
                if (HandFrame.TryGetPose(h.joints, side, out Pose jointPose)) basePose = jointPose;
            }

            Quaternion rot = basePose.rotation * Quaternion.Euler(h.rotationOffsetEuler);
            Vector3 pos = basePose.position + rot * h.positionOffset;
            h.raw = new Pose(pos, rot);

            if (!h.trackedLastFrame)
            {
                // Re-acquired: snap instead of smoothing from a stale pose.
                h.trackedSince = Time.time;
                h.smoothed = h.raw;
            }
            else
            {
                float dt = Time.deltaTime;
                float kp = 1f - Mathf.Exp(-positionSmoothing * dt);
                float kr = 1f - Mathf.Exp(-rotationSmoothing * dt);
                h.smoothed = new Pose(
                    Vector3.Lerp(h.smoothed.position, pos, kp),
                    Quaternion.Slerp(h.smoothed.rotation, rot, kr));
            }
            h.trackedLastFrame = true;
        }

        static bool IsRawTracked(HandSource h)
        {
            if (h.anchor == null || !h.anchor.gameObject.activeInHierarchy) return false;
            if (h.isTrackedGetter != null)
            {
                try { return h.isTrackedGetter(); }
                catch (Exception) { return false; }
            }
            return true;
        }

        /// <summary>
        /// How a hand that flickers is treated: it stays valid, at its last pose, for this long after tracking is lost,
        /// and is valid again this long after it is seen once more. Overrides what the scene holds.
        /// </summary>
        public void SetDropoutTolerance(float graceSeconds, float stableSeconds)
        {
            lostGrace = Mathf.Max(0f, graceSeconds);
            minStableTime = Mathf.Max(0f, stableSeconds);
        }

        /// <summary>True when the hand is tracked and has been stable for minStableTime.</summary>
        public bool IsValid(HandSide side)
        {
            var h = Get(side);
            return h.trackedLastFrame && Time.time - h.trackedSince >= minStableTime;
        }

        public bool BothValid => IsValid(HandSide.Left) && IsValid(HandSide.Right);

        public bool TryGetPose(HandSide side, out Pose pose)
        {
            var h = Get(side);
            pose = h.raw;
            return IsValid(side);
        }

        public bool TryGetSkeletonPose(HandSide side, out Transform skeleton, out Pose pose)
        {
            var hand = Get(side);
            skeleton = hand.skeletonRoot;
            pose = default;
            return skeleton != null && IsValid(side) && HandFrame.TryGetPose(hand.joints, side, out pose);
        }

        public bool TryGetSmoothedPose(HandSide side, out Pose pose)
        {
            var h = Get(side);
            pose = h.smoothed;
            return IsValid(side);
        }

        static Func<bool> BuildTrackedGetter(Component c)
        {
            if (c == null) return null;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = c.GetType();

            foreach (string name in new[] { "IsTracked", "isTracked" })
            {
                PropertyInfo prop = t.GetProperty(name, flags);
                if (prop != null && prop.PropertyType == typeof(bool) && prop.GetGetMethod(true) != null)
                    return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), c, prop.GetGetMethod(true));

                FieldInfo field = t.GetField(name, flags);
                if (field != null && field.FieldType == typeof(bool))
                    return () => c != null && (bool)field.GetValue(c);
            }

            Debug.LogWarning($"[TrackedHandPoseProvider] {t.Name} has no bool IsTracked member; " +
                             "falling back to the anchor's active state.", c);
            return null;
        }
    }
}
