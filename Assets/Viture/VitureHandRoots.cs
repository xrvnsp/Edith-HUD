using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace SuryaMR
{
    /// <summary>
    /// The user's hands on VITURE glasses. The glasses' hand tracking arrives as a standard XR Hands skeleton,
    /// so each hand is a rigged hand model that the XR Hands skeleton driver moves. The yoga scene then reads
    /// the fingertips from the model's joints, the same as with any other glasses.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class VitureHandRoots : MonoBehaviour, IHandRoots
    {
        [Tooltip("Hand model with an XRHandSkeletonDriver, e.g. the XR Hands sample's Left Hand Tracking prefab.")]
        [SerializeField] GameObject leftHandPrefab;
        [SerializeField] GameObject rightHandPrefab;
        [Tooltip("The tracking space the glasses report poses in: the XR Origin's Camera Offset.")]
        [SerializeField] Transform trackingSpace;

        /// <summary>Tells the pose provider whether a hand is seen. The hand model itself stays active.</summary>
        public sealed class TrackedFlag : MonoBehaviour
        {
            public bool IsTracked { get; internal set; }
        }

        Transform left, right;
        TrackedFlag leftFlag, rightFlag;
        XRHandSubsystem hands;
        VitureHandPrediction leftAhead, rightAhead;
        static readonly System.Collections.Generic.List<XRHandSubsystem> subsystems =
            new System.Collections.Generic.List<XRHandSubsystem>();

        public Transform HandRoot(int side) => side == 0 ? left : right;
        public Component TrackingState(int side) => side == 0 ? leftFlag : rightFlag;

        void Awake()
        {
            if (trackingSpace == null)
            {
                var camera = Camera.main;
                trackingSpace = camera != null && camera.transform.parent != null ? camera.transform.parent : transform;
            }

            (left, leftFlag) = Create(leftHandPrefab, "Left Hand (VITURE)");
            (right, rightFlag) = Create(rightHandPrefab, "Right Hand (VITURE)");
            if (left != null) leftAhead = left.gameObject.AddComponent<VitureHandPrediction>();
            if (right != null) rightAhead = right.gameObject.AddComponent<VitureHandPrediction>();
        }

        (Transform, TrackedFlag) Create(GameObject prefab, string name)
        {
            if (prefab == null)
            {
                Debug.LogError("[VitureHandRoots] A hand model prefab is not set.", this);
                return (null, null);
            }

            var instance = Instantiate(prefab, trackingSpace);
            instance.name = name;
            // The sample model updates only just before drawing. Also update before the scripts run, so the
            // fingertips they read are this frame's and not the last frame's.
            var events = instance.GetComponent<XRHandTrackingEvents>();
            if (events != null)
                events.updateType = XRHandTrackingEvents.UpdateTypes.Dynamic | XRHandTrackingEvents.UpdateTypes.BeforeRender;
            // The glasses report no palm bones; keep the model's palm from collapsing.
            instance.AddComponent<VitureHandPalmFix>();
            return (instance.transform, instance.AddComponent<TrackedFlag>());
        }

        float leftUpdated = -1f, rightUpdated = -1f;
        const float JointTimeout = 0.08f;

        void RecordJoints(XRHandSubsystem source, XRHandSubsystem.UpdateSuccessFlags flags, XRHandSubsystem.UpdateType phase)
        {
            if ((flags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints) != 0) leftUpdated = Time.unscaledTime;
            if ((flags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints) != 0) rightUpdated = Time.unscaledTime;
        }

        void OnDisable()
        {
            if (hands != null) hands.updatedHands -= RecordJoints;
            hands = null;
            leftUpdated = rightUpdated = -1f;
            if (leftFlag != null) leftFlag.IsTracked = false;
            if (rightFlag != null) rightFlag.IsTracked = false;
        }

        void Update()
        {
            if (hands == null || !hands.running)
            {
                if (hands != null) hands.updatedHands -= RecordJoints;
                hands = null;
                SubsystemManager.GetSubsystems(subsystems);
                foreach (var subsystem in subsystems)
                    if (subsystem.running) { hands = subsystem; hands.updatedHands += RecordJoints; break; }
            }

            if (leftFlag != null) leftFlag.IsTracked = hands != null && hands.leftHand.isTracked && Time.unscaledTime - leftUpdated <= JointTimeout;
            if (rightFlag != null) rightFlag.IsTracked = hands != null && hands.rightHand.isTracked && Time.unscaledTime - rightUpdated <= JointTimeout;

            if (leftAhead != null) leftAhead.Follow(hands != null ? hands.leftHand : default);
            if (rightAhead != null) rightAhead.Follow(hands != null ? hands.rightHand : default);
        }
    }
}
