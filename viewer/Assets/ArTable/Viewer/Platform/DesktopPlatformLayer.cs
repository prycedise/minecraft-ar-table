using UnityEngine;

namespace ArTable.Viewer.Platform
{
    /// <summary>Editor/desktop stand-in: the miniature sits at the scene origin at one unit per block.</summary>
    public sealed class DesktopPlatformLayer : MonoBehaviour, IPlatformLayer
    {
        [Tooltip("Unity units per Minecraft block. 1 is easiest to look at in the editor; 0.02 is the planned AR size.")]
        [SerializeField] private float unitsPerBlock = 1f;

        public string DisplayName => "Desktop";

        public bool TryGetPlacement(out Pose pose, out float scale)
        {
            pose = new Pose(transform.position, transform.rotation);
            scale = unitsPerBlock;
            return true;
        }

        public bool TryGetSelectRay(out Ray ray)
        {
            ray = default;
            Camera cam = Camera.main;
            if (cam == null || !DesktopInput.LeftClickDown) return false;
            ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            return true;
        }
    }
}
