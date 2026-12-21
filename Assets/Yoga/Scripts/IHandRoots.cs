using UnityEngine;

namespace SuryaMR
{
    /// <summary>Where the tracked hands are, whichever glasses provide them.</summary>
    public interface IHandRoots
    {
        /// <summary>Root of the left (0) or right (1) hand model, or null until it exists.</summary>
        Transform HandRoot(int side);

        /// <summary>
        /// Component with a bool IsTracked member that says whether that hand is seen right now, or null when the
        /// hand model is only active while the hand is tracked.
        /// </summary>
        Component TrackingState(int side);
    }
}
