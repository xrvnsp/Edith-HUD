using System;
using UnityEngine;

namespace SuryaMR
{
    /// <summary>
    /// A physical-feeling button pressed with the index fingertip. The front face is the button's local
    /// XY plane at z = 0, facing the user (-Z); pushing moves the fingertip toward +Z. A press only counts
    /// when the fingertip enters from the front, so brushing past from the side or behind doesn't trigger it.
    /// </summary>
    public class PokeButton : MonoBehaviour
    {
        [Header("Shape (metres, button local space)")]
        [SerializeField] Vector2 faceSize = new Vector2(0.12f, 0.06f);
        [Tooltip("Extra tolerance around the face edges.")]
        [SerializeField, Min(0f)] float edgeMargin = 0.01f;
        [Tooltip("How far in front of the face the fingertip counts as hovering.")]
        [SerializeField, Min(0.01f)] float hoverDistance = 0.10f;
        [Tooltip("How far the fingertip must push in to press.")]
        [SerializeField, Min(0.002f)] float pressDepth = 0.012f;
        [SerializeField, Min(0f)] float cooldown = 0.8f;
        [Tooltip("How far past the face a fingertip still counts. Camera hand tracking judges depth roughly, " +
                 "so this is generous.")]
        [SerializeField, Min(0.02f)] float reachBehind = 0.15f;

        [Header("Visuals")]
        [Tooltip("Moves in with the fingertip (holds the cap mesh and label).")]
        [SerializeField] Transform cap;
        [SerializeField] Renderer capRenderer;
        [SerializeField] Color color = Color.white;
        [SerializeField, Range(0f, 1f)] float hoverBrighten = 0.3f;
        [SerializeField, Range(0f, 1f)] float pressedDarken = 0.35f;

        public event Action Pressed;

        /// <summary>Closest tracked index fingertip to the button this frame (infinity when none).</summary>
        public float NearestFingertipDistance { get; private set; } = float.PositiveInfinity;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        TrackedHandPoseProvider hands;
        readonly bool[] armed = new bool[2];
        Vector3 capRest;
        float lastPress = -10f;
        MaterialPropertyBlock block;

        public void Init(TrackedHandPoseProvider provider) => hands = provider;

        /// <summary>Sets up a button that was built in code.</summary>
        public void Configure(Transform capTransform, Renderer capMesh, Color c, Vector2 size)
        {
            cap = capTransform;
            capRenderer = capMesh;
            faceSize = size;
            if (cap != null) capRest = cap.localPosition;
            SetColor(c);
        }

        // A button that is hidden and shown again must see the fingertip in front of it before it can be pressed.
        void OnDisable() => System.Array.Clear(armed, 0, armed.Length);

        /// <summary>Changes the button's colour (e.g. on a cloned button).</summary>
        public void SetColor(Color c) { color = c; ApplyColor(c); }

        /// <summary>Changes the pressable face size (e.g. after widening a cloned button).</summary>
        public void SetFaceSize(Vector2 size) => faceSize = size;

        void Awake()
        {
            if (cap != null) capRest = cap.localPosition;
            block = new MaterialPropertyBlock();
            ApplyColor(color);
        }

        void Update()
        {
            float push = 0f;
            bool hover = false;
            NearestFingertipDistance = float.PositiveInfinity;

            if (hands != null)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (!hands.TryGetIndexTip((HandSide)i, out Vector3 tip)) { armed[i] = false; continue; }

                    NearestFingertipDistance = Mathf.Min(NearestFingertipDistance, Vector3.Distance(tip, transform.position));
                    Vector3 l = transform.InverseTransformPoint(tip);

                    bool overFace = Mathf.Abs(l.x) <= faceSize.x * 0.5f + edgeMargin &&
                                    Mathf.Abs(l.y) <= faceSize.y * 0.5f + edgeMargin;
                    if (!overFace || l.z < -hoverDistance || l.z > reachBehind) { armed[i] = false; continue; }

                    hover = true;
                    if (l.z < 0f) { armed[i] = true; continue; } // in front of the face: ready to press

                    push = Mathf.Max(push, l.z);
                    if (armed[i] && l.z >= pressDepth && Time.time - lastPress >= cooldown)
                    {
                        lastPress = Time.time;
                        armed[i] = false; // must pull back out before the next press
                        Pressed?.Invoke();
                        if (!isActiveAndEnabled) return; // the press hid or locked this button: keep what the handler set
                    }
                }
            }

            if (cap != null) cap.localPosition = capRest + Vector3.forward * Mathf.Clamp(push, 0f, pressDepth);

            Color c = color;
            if (Time.time - lastPress < 0.25f) c = Color.Lerp(color, Color.black, pressedDarken);
            else if (hover) c = Color.Lerp(color, Color.white, hoverBrighten);
            ApplyColor(c);
        }

        void ApplyColor(Color c)
        {
            if (capRenderer == null || block == null) return;
            capRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            block.SetColor(ColorId, c);
            capRenderer.SetPropertyBlock(block);
        }
    }
}
