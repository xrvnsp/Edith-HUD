#if UNITY_STANDALONE_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace SuryaMR
{
    /// <summary>
    /// Shows in the PC window what the wearer sees: the glasses' RGB camera, which Windows lists as an ordinary
    /// webcam, with the HUD drawn over it. It adds itself to the Windows program; the scene needs nothing for it.
    ///
    /// The camera picture arrives late, so the drawing is kept and shown that much later too ( , and . change how
    /// much).
    ///
    /// The camera is not the eye, so where it sits, where it points and how wide it sees have to be measured once:
    /// press C, hold your hands up, then click your real fingertips on the frozen picture. The app knows where
    /// those fingertips are in 3D and fits the camera to the clicks (PcCameraFit). H hides the help, [ and ]
    /// change the size by hand, the arrow keys move the drawing, R forgets the measurement, M turns the camera
    /// picture off and on, and - and = change how far ahead the hands are drawn (VitureHandPrediction).
    /// </summary>
    public sealed class PcMirrorView : MonoBehaviour
    {
        private enum Stage { Live, Countdown, Clicking }

        private const int FeedLayer = 31;
        private const string Saved = "PcMirror.Model2", SavedDelay = "PcMirror.Delay";

        // How late the webcam picture is. The drawing is held back by the same time.
        private const float DefaultDelay = 0.12f, MaxDelay = 0.3f;
        private const int Slots = 20;
        private const float SlotEvery = 0.015f;
        // A measurement off by more than this part of the picture's height is thrown away.
        private const float WorstError = 0.04f;

        // A first guess, read off the Luma Ultra: the camera looks a little up from the view.
        private static PcCameraFit.Model FirstGuess => new PcCameraFit.Model
        {
            position = Vector3.zero,
            euler = new Vector3(-8f, 0f, 0f),
            fov = 50f
        };

        private static readonly (XRHandJointID joint, string name)[] Tips =
        {
            (XRHandJointID.ThumbTip, "THUMB"), (XRHandJointID.IndexTip, "INDEX"), (XRHandJointID.MiddleTip, "MIDDLE"),
            (XRHandJointID.RingTip, "RING"), (XRHandJointID.LittleTip, "LITTLE")
        };

        private Camera head, spectator, background;
        private RawImage picture, drawing;
        private Material drawingMaterial;
        private readonly RenderTexture[] slots = new RenderTexture[Slots];
        private readonly float[] slotTimes = new float[Slots];
        private int slot;
        private float delay, lastSlot;
        private readonly Queue<(float time, List<(Vector3 point, string name)> tips)> history =
            new Queue<(float, List<(Vector3, string)>)>();
        private AspectRatioFitter fitter;
        private WebCamTexture webcam;
        private PcCameraFit.Model model;
        private readonly List<PcCameraFit.Sample> samples = new List<PcCameraFit.Sample>();
        private readonly List<(Vector3 point, string name)> pending = new List<(Vector3, string)>();
        private readonly List<Vector2> clicked = new List<Vector2>();
        private static readonly List<XRHandSubsystem> handSystems = new List<XRHandSubsystem>();
        private Stage stage;
        private float countdownEnds;
        private int next;
        private bool feedOn = true, help = true;
        private string message = "";
        private int frames;
        private float reportAt = -1f;
        private GUIStyle style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (!Application.isEditor)
                new GameObject("PC Mirror View", typeof(PcMirrorView));
        }

        private IEnumerator Start()
        {
            while (Camera.main == null) yield return null;
            head = Camera.main;
            model = Load();
            delay = PlayerPrefs.GetFloat(SavedDelay, DefaultDelay);

            // Full screen on the monitor the window opened on. Alt+Enter goes back to a window.
            var display = Screen.mainWindowDisplayInfo;
            Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
            StopHeadsetMirror();
            CreateCameras();
            OpenWebcam();
        }

        // Unity would otherwise copy one eye over the window, on top of what is drawn here.
        private static void StopHeadsetMirror()
        {
            XRSettings.gameViewRenderMode = GameViewRenderMode.None;
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var display in displays)
                display.SetPreferredMirrorBlitMode(XRMirrorViewBlitMode.None);
        }

        private void CreateCameras()
        {
            background = NewCamera("Camera Picture", 10);
            background.clearFlags = CameraClearFlags.SolidColor;
            background.backgroundColor = Color.black;
            background.cullingMask = 1 << FeedLayer;

            var canvasObject = new GameObject("Camera Picture Canvas", typeof(Canvas)) { layer = FeedLayer };
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = background;
            canvas.planeDistance = 10f;

            var pictureObject = new GameObject("Picture", typeof(RawImage), typeof(AspectRatioFitter)) { layer = FeedLayer };
            pictureObject.transform.SetParent(canvasObject.transform, false);
            picture = pictureObject.GetComponent<RawImage>();
            picture.enabled = false;
            fitter = pictureObject.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

            // Made after the picture, so it lies on top of it.
            var drawingObject = new GameObject("Drawing", typeof(RawImage)) { layer = FeedLayer };
            drawingObject.transform.SetParent(canvasObject.transform, false);
            drawing = drawingObject.GetComponent<RawImage>();
            var area = drawing.rectTransform;
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = area.offsetMax = Vector2.zero;
            drawingMaterial = new Material(Resources.Load<Shader>("PcMirror/Overlay"));
            drawing.material = drawingMaterial;
            drawing.enabled = false;

            spectator = NewCamera("Spectator", 11);
        }

        private Camera NewCamera(string name, int depth)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var camera = go.AddComponent<Camera>();
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.depth = depth;
            return camera;
        }

        // The glasses' camera shows up as "USB Camera". -mirrorCamera "name" picks another one.
        private void OpenWebcam()
        {
            var names = WebCamTexture.devices.Select(device => device.name).ToArray();
            Debug.Log($"[PcMirror] Cameras: {(names.Length == 0 ? "none" : string.Join(", ", names))}");
            if (names.Length == 0) return;

            var arguments = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(arguments, "-mirrorCamera");
            string wanted = at >= 0 && at + 1 < arguments.Length ? arguments[at + 1] : "USB Camera";
            string chosen = names.FirstOrDefault(n => n.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0) ?? names[0];

            webcam = new WebCamTexture(chosen, 1920, 1080, 30);
            picture.texture = webcam;
            webcam.Play();
            reportAt = Time.unscaledTime + 5f;
            Debug.Log($"[PcMirror] Opening camera: {chosen}");
        }

        private float PictureAspect => webcam != null && webcam.width > 16 ? (float)webcam.width / webcam.height : 16f / 9f;

        // Where the camera picture lies in the window. It fills the window, so one side may be cut off.
        private Rect PictureRect()
        {
            float aspect = PictureAspect, width = Screen.width, height = Screen.height;
            if (width / height > aspect) height = width / aspect;
            else width = height * aspect;
            return new Rect((Screen.width - width) / 2f, (Screen.height - height) / 2f, width, height);
        }

        private void Update()
        {
            if (spectator == null) return;
            ReadKeys();
            RecordHands();
            if (stage == Stage.Countdown && Time.unscaledTime >= countdownEnds) Freeze();

            if (webcam == null) return;
            if (webcam.didUpdateThisFrame)
            {
                frames++;
                // The size is only known once frames arrive.
                if (webcam.width > 16)
                {
                    fitter.aspectRatio = PictureAspect;
                    picture.uvRect = webcam.videoVerticallyMirrored ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1);
                    picture.rectTransform.localEulerAngles = new Vector3(0, 0, -webcam.videoRotationAngle);
                    picture.enabled = true;
                }
            }
            if (reportAt >= 0f && Time.unscaledTime >= reportAt)
            {
                reportAt = -1f;
                Debug.Log($"[PcMirror] Camera {webcam.width}x{webcam.height}, {frames} frames in 5 s, playing={webcam.isPlaying}");
            }
        }

        // After the head has moved this frame.
        private void LateUpdate()
        {
            if (spectator == null || head == null) return;

            bool showPicture = picture.enabled && (stage != Stage.Live || feedOn);
            background.enabled = showPicture;
            // The drawing is left out while the picture is frozen, so that only real fingers can be clicked.
            bool draw = stage != Stage.Clicking;
            RenderTexture target = draw && showPicture ? NextSlot() : null;
            drawing.enabled = draw && showPicture && ShowDelayed();
            // With a picture behind, the HUD is drawn into a slot now and reaches the window after the delay.
            spectator.enabled = draw && (!showPicture || target != null);
            if (!spectator.enabled) return;

            spectator.CopyFrom(head);
            spectator.stereoTargetEye = StereoTargetEyeMask.None;
            spectator.targetTexture = target;
            spectator.depth = 11;
            spectator.rect = new Rect(0, 0, 1, 1);
            spectator.ResetAspect();
            spectator.ResetWorldToCameraMatrix();
            spectator.ResetProjectionMatrix();
            // A window wider than the camera picture cuts off its top and bottom.
            float shown = Mathf.Min(1f, Screen.height / PictureRect().height);
            spectator.fieldOfView = 2f * Mathf.Atan(Mathf.Tan(model.fov * 0.5f * Mathf.Deg2Rad) * shown) * Mathf.Rad2Deg;
            spectator.cullingMask = head.cullingMask & ~(1 << FeedLayer);
            if (showPicture)
            {
                spectator.clearFlags = CameraClearFlags.SolidColor;
                spectator.backgroundColor = Color.clear;
            }
            spectator.transform.SetPositionAndRotation(head.transform.TransformPoint(model.position),
                head.transform.rotation * Quaternion.Euler(model.euler));
        }

        // A texture to draw this moment's HUD into, or null when the last one is recent enough.
        private RenderTexture NextSlot()
        {
            if (Time.unscaledTime - lastSlot < SlotEvery) return null;
            lastSlot = Time.unscaledTime;
            slot = (slot + 1) % Slots;
            var texture = slots[slot];
            if (texture == null || texture.width != Screen.width || texture.height != Screen.height)
            {
                if (texture != null) texture.Release();
                // No anti-aliasing: twenty of these at full-screen size already take much graphics memory.
                texture = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
                texture.Create();
                slots[slot] = texture;
            }
            slotTimes[slot] = Time.unscaledTime;
            return texture;
        }

        // Puts up the HUD drawn one delay ago. The one being drawn now is not used yet.
        private bool ShowDelayed()
        {
            float wanted = Time.unscaledTime - delay, best = float.MaxValue;
            RenderTexture chosen = null;
            for (int i = 0; i < Slots; i++)
            {
                if (slots[i] == null || slotTimes[i] >= Time.unscaledTime) continue;
                float away = Mathf.Abs(slotTimes[i] - wanted);
                if (away >= best) continue;
                best = away;
                chosen = slots[i];
            }
            drawing.texture = chosen;
            return chosen != null;
        }

        // Keeps where the fingertips were over the last half second, to match them with the late picture.
        private void RecordHands()
        {
            var tips = new List<(Vector3 point, string name)>();
            handSystems.Clear();
            SubsystemManager.GetSubsystems(handSystems);
            var hands = handSystems.FirstOrDefault(system => system.running);
            Transform space = head.transform.parent;
            if (hands != null)
            {
                foreach (var (hand, side) in new[] { (hands.leftHand, "LEFT"), (hands.rightHand, "RIGHT") })
                {
                    if (!hand.isTracked) continue;
                    foreach (var (joint, name) in Tips)
                    {
                        if (!hand.GetJoint(joint).TryGetPose(out Pose pose)) continue;
                        Vector3 world = space != null ? space.TransformPoint(pose.position) : pose.position;
                        tips.Add((head.transform.InverseTransformPoint(world), $"{side} {name}"));
                    }
                }
            }
            history.Enqueue((Time.unscaledTime, tips));
            while (Time.unscaledTime - history.Peek().time > MaxDelay + 0.2f) history.Dequeue();
        }

        private void ReadKeys()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null) return;

            if (keyboard.hKey.wasPressedThisFrame) help = !help;
            if (stage == Stage.Clicking)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) Resume("Cancelled.");
                else if (keyboard.backspaceKey.wasPressedThisFrame || (mouse != null && mouse.rightButton.wasPressedThisFrame))
                    Advance(null);
                else if (mouse != null && mouse.leftButton.wasPressedThisFrame) Advance(mouse.position.ReadValue());
                return;
            }

            if (keyboard.cKey.wasPressedThisFrame && webcam != null && picture.enabled)
            {
                stage = Stage.Countdown;
                countdownEnds = Time.unscaledTime + 3f;
                help = true;
            }

            float step = 10f * Time.unscaledDeltaTime;
            if (keyboard.leftBracketKey.isPressed) model.fov = Mathf.Min(model.fov + step, 110f);
            if (keyboard.rightBracketKey.isPressed) model.fov = Mathf.Max(model.fov - step, 20f);
            // Moving the drawing one way means turning the camera that draws it the other way.
            if (keyboard.leftArrowKey.isPressed) model.euler.y += step;
            if (keyboard.rightArrowKey.isPressed) model.euler.y -= step;
            if (keyboard.upArrowKey.isPressed) model.euler.x += step;
            if (keyboard.downArrowKey.isPressed) model.euler.x -= step;
            if (keyboard.rKey.wasPressedThisFrame)
            {
                model = FirstGuess;
                delay = DefaultDelay;
                samples.Clear();
                message = "Measurement forgotten.";
                Save();
            }
            if (keyboard.mKey.wasPressedThisFrame) feedOn = !feedOn;
            float held = 0.1f * Time.unscaledDeltaTime;
            // How far ahead the hands are drawn, in the glasses and here.
            if (keyboard.minusKey.wasPressedThisFrame) VitureHandPrediction.Lead -= 0.01f;
            if (keyboard.equalsKey.wasPressedThisFrame) VitureHandPrediction.Lead += 0.01f;
            if (keyboard.periodKey.isPressed) delay = Mathf.Min(delay + held, MaxDelay);
            if (keyboard.commaKey.isPressed) delay = Mathf.Max(delay - held, 0f);
        }

        // Holds the picture still and notes where the fingertips were when it was taken.
        private void Freeze()
        {
            pending.Clear();
            clicked.Clear();
            // The picture on screen shows the hands as they were one delay ago.
            float wanted = Time.unscaledTime - delay;
            pending.AddRange(history.OrderBy(entry => Mathf.Abs(entry.time - wanted)).First().tips);

            if (pending.Count == 0)
            {
                stage = Stage.Live;
                message = "No hands were seen. Press C and try again with your hands in front of you.";
                return;
            }
            webcam.Pause();
            next = 0;
            stage = Stage.Clicking;
        }

        // A click records the fingertip that was asked for; no click skips it.
        private void Advance(Vector2? click)
        {
            if (click.HasValue)
            {
                Rect area = PictureRect();
                var uv = new Vector2((click.Value.x - area.x) / area.width, (click.Value.y - area.y) / area.height);
                samples.Add(new PcCameraFit.Sample { point = pending[next].point, uv = uv });
                clicked.Add(click.Value);
            }
            if (++next < pending.Count) return;

            if (samples.Count < 4)
            {
                Resume("Too few points. Press C again and click at least four fingertips.");
                return;
            }
            float aspect = PictureAspect;
            foreach (var sample in samples)
                Debug.Log($"[PcMirror] sample point={sample.point.ToString("F3")} picture={sample.uv.ToString("F3")}");
            float before = PcCameraFit.Error(model, samples, aspect);
            var fitted = PcCameraFit.Solve(FirstGuess, samples, aspect);
            float after = PcCameraFit.Error(fitted, samples, aspect);
            Debug.Log($"[PcMirror] fit error {after:F3} position={fitted.position.ToString("F3")} euler={fitted.euler.ToString("F1")} fov={fitted.fov:F1}");
            if (after > WorstError)
            {
                samples.RemoveRange(samples.Count - clicked.Count, clicked.Count);
                Resume($"Not used: the clicks did not fit (off by {after * Screen.height:0} px). Press C and hold very still.");
                return;
            }
            model = fitted;
            Save();
            string result = $"Lined up with {samples.Count} points, off by about {after * Screen.height:0} px (was {before * Screen.height:0}).";
            Debug.Log($"[PcMirror] {result}");
            Resume(result + " Press C again with your hand nearer or farther to improve it.");
        }

        private void Resume(string text)
        {
            message = text;
            stage = Stage.Live;
            webcam.Play();
        }

        private void OnGUI()
        {
            if (spectator == null) return;
            if (style == null) style = new GUIStyle(GUI.skin.box) { fontSize = 20, wordWrap = true, alignment = TextAnchor.MiddleLeft };

            if (stage == Stage.Clicking)
            {
                foreach (var point in clicked)
                    GUI.Box(new Rect(point.x - 6, Screen.height - point.y - 6, 12, 12), GUIContent.none);
            }
            if (!help) return;

            string text;
            if (stage == Stage.Countdown)
                text = $"Hold your hands up, open and still... {Mathf.CeilToInt(countdownEnds - Time.unscaledTime)}";
            else if (stage == Stage.Clicking)
                text = $"Click the tip of your {pending[next].name} finger on the picture.   Backspace: skip it   Esc: cancel";
            else
                text = (message.Length > 0 ? message + "\n" : "") +
                       $"C: line up   , . : delay {delay * 1000f:0} ms   - = : hand lead {VitureHandPrediction.Lead * 1000f:0} ms   [ ]: size   arrows: move   R: reset   M: camera   H: hide";
            GUI.Box(new Rect(10, 10, Screen.width - 20, 64), text, style);
        }

        private static PcCameraFit.Model Load()
        {
            string json = PlayerPrefs.GetString(Saved, "");
            return json.Length > 0 ? JsonUtility.FromJson<PcCameraFit.Model>(json) : FirstGuess;
        }

        private void Save()
        {
            PlayerPrefs.SetString(Saved, JsonUtility.ToJson(model));
            PlayerPrefs.SetFloat(SavedDelay, delay);
            PlayerPrefs.Save();
        }

        private void OnDestroy()
        {
            if (spectator != null) Save();
            if (webcam != null) webcam.Stop();
            foreach (var texture in slots)
                if (texture != null) texture.Release();
            if (drawingMaterial != null) Destroy(drawingMaterial);
        }
    }
}
#endif
