using UnityEngine;
using UnityEngine.XR;

namespace SuryaMR
{
    /// <summary>
    /// Whether the glasses are tracking the head. XREAL reports the head through the classic XR input devices;
    /// VITURE's runtime feeds only the Input System (an XRHMD), so the classic device is missing there. Asking
    /// only the classic device made the yoga guide wait for a "tracked head" that never came, so no guide
    /// hands and no avatar ever appeared.
    /// </summary>
    public static class HeadPresence
    {
        public static bool IsTracked()
        {
            InputDevice d = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (d.isValid)
            {
                if (d.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked)) return tracked;
                if (d.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state))
                    return (state & InputTrackingState.Position) != 0;
                return true;
            }

            var hmd = UnityEngine.InputSystem.InputSystem.GetDevice<UnityEngine.InputSystem.XR.XRHMD>();
            if (hmd != null)
            {
                if (hmd.isTracked.isPressed) return true;
                if (hmd.trackingState.ReadValue() != 0) return true;
                // Some runtimes leave the tracking flags unset: a head that has moved off the origin is tracked.
                if (hmd.centerEyePosition.ReadValue().sqrMagnitude > 1e-6f) return true;
            }

            return Application.isEditor; // no XR device at all: allow Editor testing only
        }
    }
}
