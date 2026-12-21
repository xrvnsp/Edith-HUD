using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace SuryaMR
{
    /// <summary>
    /// Stops the hand model's palm from collapsing. VITURE's hand tracking has no metacarpal joints (the five
    /// palm bones), but the XR Hands skeleton driver still places the finger joints relative to the wrist and
    /// writes an empty pose onto the metacarpal bones those joints hang from. The palm, which is skinned to those
    /// bones, then folds into the wrist ("crushed"), and the fingers are shifted by the bones' rest offsets.
    ///
    /// After the driver has run, this puts each metacarpal bone back at its rest pose (the palm stays rigid with
    /// the wrist, as a real palm nearly is) and re-expresses the proximal joint's pose relative to that bone, so
    /// every finger joint still ends up exactly where the glasses measured it.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VitureHandPalmFix : MonoBehaviour
    {
        struct Chain
        {
            public Transform metacarpal, proximal;
            public Vector3 restPosition;
            public Quaternion restRotation;
        }

        readonly List<Chain> chains = new List<Chain>(5);
        XRHandTrackingEvents events;

        void Awake()
        {
            var driver = GetComponent<XRHandSkeletonDriver>();
            events = GetComponent<XRHandTrackingEvents>();
            if (driver == null || events == null) { enabled = false; return; }

            var joints = new Dictionary<XRHandJointID, Transform>();
            foreach (var reference in driver.jointTransformReferences)
                if (reference.jointTransform != null) joints[reference.xrHandJointID] = reference.jointTransform;

            Add(joints, XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal);
            Add(joints, XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal);
            Add(joints, XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal);
            Add(joints, XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal);
            Add(joints, XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal);

            // Added after the skeleton driver's own listener (it subscribed when the model was enabled), so
            // this runs once the driver has written the joint poses.
            if (chains.Count > 0) events.jointsUpdated.AddListener(OnJointsUpdated);
        }

        void OnDestroy()
        {
            if (events != null) events.jointsUpdated.RemoveListener(OnJointsUpdated);
        }

        void Add(Dictionary<XRHandJointID, Transform> joints, XRHandJointID metacarpal, XRHandJointID proximal)
        {
            if (!joints.TryGetValue(metacarpal, out Transform m) || !joints.TryGetValue(proximal, out Transform p)) return;
            if (p.parent != m) return; // not the standard rig; leave it alone
            chains.Add(new Chain
            {
                metacarpal = m,
                proximal = p,
                restPosition = m.localPosition,
                restRotation = m.localRotation,
            });
        }

        void OnJointsUpdated(XRHandJointsUpdatedEventArgs args)
        {
            // Other runtimes (the PC build) may measure the palm bones. The driver's result is then already right,
            // and moving the bones would bend the fingers. The neckband keeps the fix as it was.
            if (Application.platform != RuntimePlatform.Android &&
                args.hand.GetJoint(XRHandJointID.IndexMetacarpal).TryGetPose(out Pose palm) && palm.position != Vector3.zero)
                return;

            for (int i = 0; i < chains.Count; i++)
            {
                Chain c = chains[i];
                // The driver left the proximal pose relative to the wrist; re-express it relative to the metacarpal.
                Vector3 relPos = c.proximal.localPosition;
                Quaternion relRot = c.proximal.localRotation;
                Quaternion inv = Quaternion.Inverse(c.restRotation);
                c.metacarpal.SetLocalPositionAndRotation(c.restPosition, c.restRotation);
                c.proximal.SetLocalPositionAndRotation(inv * (relPos - c.restPosition), inv * relRot);
            }
        }
    }
}
