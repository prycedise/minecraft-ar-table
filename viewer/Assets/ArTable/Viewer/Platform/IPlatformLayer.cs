using UnityEngine;

namespace ArTable.Viewer.Platform
{
    /// <summary>
    /// Everything device-specific the viewer needs: where the miniature sits, how big it is, and where
    /// the user is pointing. Desktop, Android (ARCore) and Meta Quest each implement this; meshing and
    /// networking never see it.
    /// </summary>
    public interface IPlatformLayer
    {
        string DisplayName { get; }

        /// <summary>
        /// Where the bottom centre of the region goes in Unity world space, and the size of one block
        /// in Unity units (metres in AR). False while nothing is placed yet (e.g. no table plane tapped).
        /// </summary>
        bool TryGetPlacement(out Pose pose, out float unitsPerBlock);

        /// <summary>A select ray this frame: mouse click, screen tap or air tap. Used for editing later.</summary>
        bool TryGetSelectRay(out Ray ray);
    }
}
