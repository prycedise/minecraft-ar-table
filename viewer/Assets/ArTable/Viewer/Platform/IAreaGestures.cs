using UnityEngine;

namespace ArTable.Viewer.Platform
{
    /// <summary>Optional for platform layers whose table scale the viewer may change, e.g. to fit a resized area.</summary>
    public interface IScalablePlacement
    {
        /// <summary>Multiplies the size of one block on the table by <paramref name="factor"/> (within the layer's limits).</summary>
        void ScaleBy(float factor);
    }

    /// <summary>
    /// Optional for platform layers with a hand or controller that can hold a pinch on the world: the viewer
    /// uses it to drag the miniature around (pan the area) in Look mode.
    /// </summary>
    public interface IGrabSource
    {
        /// <summary>True while a pinch that started on the world (not the HUD, not a two-hand gesture) is held.</summary>
        bool TryGetGrab(out Vector3 handPosition);
    }
}
