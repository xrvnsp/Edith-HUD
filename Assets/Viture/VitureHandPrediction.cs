using UnityEngine;
using UnityEngine.XR.Hands;

namespace SuryaMR
{
    /// <summary>
    /// Draws a tracked hand a little ahead of its last reading, to make up for the time hand tracking takes: the
    /// wearer sees their own hands through the lenses with no delay at all. Only the whole hand is moved, along
    /// the wrist's recent motion; the fingers stay as tracked.
    /// </summary>
    public sealed class VitureHandPrediction : MonoBehaviour
    {
        const string Saved = "Hands.Lead";
        public const float MaxLead = 0.15f;

        // Only tried on the PC glasses so far, so other builds start with it off.
#if UNITY_STANDALONE_WIN
        const float DefaultLead = 0.06f;
#else
        const float DefaultLead = 0f;
#endif

        // Motion is read over this long, so that several camera readings (25 a second) are included.
        const float Window = 0.1f;
        // Below the first speed the hand is taken to be still (tracking noise); above the second the full lead applies.
        const float StillSpeed = 0.04f, MovingSpeed = 0.25f;
        const float MaxOffset = 0.08f;
        const float Settle = 0.04f;
        const int Samples = 64;

        static float? lead;

        /// <summary>How far ahead the hands are drawn, in seconds. 0 turns it off.</summary>
        public static float Lead
        {
            get => lead ?? (lead = PlayerPrefs.GetFloat(Saved, DefaultLead)).Value;
            set
            {
                lead = Mathf.Clamp(value, 0f, MaxLead);
                PlayerPrefs.SetFloat(Saved, lead.Value);
            }
        }

        readonly Vector3[] positions = new Vector3[Samples];
        readonly float[] times = new float[Samples];
        int newest, count;
        Vector3 home, offset;

        void Awake() => home = transform.localPosition;

        /// <summary>Call once a frame with the wrist's tracked pose, in the space this hand model is placed in.</summary>
        public void Follow(XRHand hand)
        {
            if (!hand.isTracked || !hand.GetJoint(XRHandJointID.Wrist).TryGetPose(out Pose wrist))
            {
                // Lost: no motion to go on until it has been seen for a while again.
                count = 0;
                offset = Vector3.zero;
                transform.localPosition = home;
                return;
            }

            float now = Time.unscaledTime;
            newest = (newest + 1) % Samples;
            positions[newest] = wrist.position;
            times[newest] = now;
            if (count < Samples) count++;

            // The oldest reading still inside the window.
            int oldest = newest;
            for (int back = 1; back < count; back++)
            {
                int i = (newest - back + Samples) % Samples;
                if (now - times[i] > Window) break;
                oldest = i;
            }

            Vector3 wanted = Vector3.zero;
            float span = now - times[oldest];
            if (span >= Window * 0.5f)
            {
                Vector3 velocity = (wrist.position - positions[oldest]) / span;
                float moving = Mathf.InverseLerp(StillSpeed, MovingSpeed, velocity.magnitude);
                wanted = Vector3.ClampMagnitude(velocity * (Lead * moving), MaxOffset);
            }

            offset = Vector3.Lerp(offset, wanted, 1f - Mathf.Exp(-Time.unscaledDeltaTime / Settle));
            transform.localPosition = home + offset;
        }
    }
}
