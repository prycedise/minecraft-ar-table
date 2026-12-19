namespace ArTable.Viewer.Platform
{
    /// <summary>Optional extra for a platform layer: hint text and buttons shown in the viewer HUD.</summary>
    public interface IPlatformHud
    {
        /// <summary>Instruction for the user right now, or null. E.g. "Point at the table and tap to place".</summary>
        string Hint { get; }

        /// <summary>Label for a platform action button, or null for no button. E.g. "Move miniature".</summary>
        string ActionLabel { get; }

        void OnAction();

        /// <summary>Extra help line shown under the status, e.g. the gesture list.</summary>
        string Controls { get; }
    }
}
