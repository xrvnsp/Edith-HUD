using UnityEngine;

namespace SuryaMR
{
    /// <summary>
    /// Finds hand joints by name (OpenXR "XRHand_*" or legacy OVR "Hand_*"/"b_l_*" names) and builds
    /// one hand frame from them: origin at the palm, +Z from wrist toward the middle knuckle,
    /// +Y out of the back of the hand. The guide model and the tracked hand use the same frame,
    /// so they line up without hand-tuned rotation offsets.
    /// </summary>
    public static class HandFrame
    {
        public class Joints
        {
            public Transform wrist, palm, index, middle, little;
            /// <summary>Index fingertip, used for poking buttons. May be null on rigs without tip joints.</summary>
            public Transform indexTip;
            /// <summary>Thumb fingertip, used for pinch detection. May be null on rigs without tip joints.</summary>
            public Transform thumbTip;
            /// <summary>Middle and ring fingertips, used to detect a closed-hand grab. May be null.</summary>
            public Transform middleTip, ringTip;
            public bool Complete => wrist != null && index != null && middle != null && little != null;
        }

        public static Joints Find(Transform root)
        {
            var j = new Joints();
            root = GetLiveSkeletonRoot(root);
            if (root == null) return j;

            int wristDepth = int.MaxValue, palmDepth = int.MaxValue;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                int depth = Depth(t, root);

                if (n.Contains("wrist") && depth < wristDepth) { j.wrist = t; wristDepth = depth; }
                else if (n.EndsWith("palm") && depth < palmDepth) { j.palm = t; palmDepth = depth; }
                else if (j.index == null && IsKnuckle(n, "index")) j.index = t;
                else if (j.middle == null && IsKnuckle(n, "middle")) j.middle = t;
                else if (j.little == null && (IsKnuckle(n, "little") || IsKnuckle(n, "pinky"))) j.little = t;
                else if (j.indexTip == null && n.Contains("indextip")) j.indexTip = t;
                else if (j.middleTip == null && n.Contains("middletip")) j.middleTip = t;
                else if (j.ringTip == null && n.Contains("ringtip")) j.ringTip = t;
                else if (j.thumbTip == null && (n.Contains("thumbtip") || n.EndsWith("thumb3") || n.EndsWith("thumb_tip"))) j.thumbTip = t;
            }
            return j;
        }

        // Meta creates equally named animated and bind-pose hierarchies.
        public static Transform GetLiveSkeletonRoot(Transform root)
        {
            if (root == null) return null;
            Transform live = root.Find("Bones");
            if (live != null) return live;
            return root.Find("BindPoses") == null ? root : null;
        }

        // "XRHand_IndexProximal" (OpenXR) or "Hand_Index1" / "b_l_index1" (legacy OVR).
        static bool IsKnuckle(string n, string finger) =>
            n.Contains(finger + "proximal") || n.EndsWith(finger + "1");

        static int Depth(Transform t, Transform root)
        {
            int d = 0;
            for (; t != null && t != root; t = t.parent) d++;
            return d;
        }

        public static bool TryGetPose(Joints j, HandSide side, out Pose pose)
        {
            pose = default;
            if (j == null || !j.Complete) return false;

            Vector3 fwd = j.middle.position - j.wrist.position;
            Vector3 across = j.index.position - j.little.position; // little → index (toward the thumb)
            if (fwd.sqrMagnitude < 1e-6f || across.sqrMagnitude < 1e-6f) return false;

            Vector3 back = side == HandSide.Right ? Vector3.Cross(across, fwd) : Vector3.Cross(fwd, across);
            if (back.sqrMagnitude < 1e-8f) return false;

            Vector3 pos = j.palm != null ? j.palm.position : Vector3.Lerp(j.wrist.position, j.middle.position, 0.5f);
            pose = new Pose(pos, Quaternion.LookRotation(fwd, back));
            return true;
        }
    }
}
