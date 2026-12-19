using UnityEngine;

namespace ArTable.Viewer.Platform
{
    /// <summary>
    /// Optional for platform layers that have a pointer every frame (a hand or controller laser), so the
    /// viewer can highlight the block it points at before the user selects it. Touch screens have no hover.
    /// </summary>
    public interface IPointerSource
    {
        /// <summary>The pointer ray in Unity world space, when it is free to aim at blocks (not on the HUD).</summary>
        bool TryGetPointerRay(out Ray ray);
    }
}
