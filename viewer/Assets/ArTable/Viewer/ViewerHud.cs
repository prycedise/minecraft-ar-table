using ArTable.Core.Net;
using ArTable.Viewer.Platform;
using UnityEngine;

namespace ArTable.Viewer
{
    /// <summary>
    /// Status panel, server address field and platform buttons, drawn with IMGUI so it needs no UI
    /// package. Scales with screen density so it is usable on phones. The address is remembered.
    /// </summary>
    public sealed class ViewerHud : MonoBehaviour
    {
        private const string UrlPrefKey = "artable.serverUrl";

        [SerializeField] private RegionViewer viewer;
        [SerializeField] private bool startExpanded = true;

        private string _urlField;
        private bool _expanded;
        private static Rect _panelRect; // in screen pixels, top-left origin

        /// <summary>True if a screen position (bottom-left origin, as Input.touches report) is over the HUD.</summary>
        public static bool IsOverHud(Vector2 screenPosition)
        {
            var guiPoint = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
            return _panelRect.Contains(guiPoint);
        }

        private void Start()
        {
            if (viewer == null) viewer = FindAnyObjectByType<RegionViewer>();
            _expanded = startExpanded;
            string saved = PlayerPrefs.GetString(UrlPrefKey, "");
            if (!string.IsNullOrEmpty(saved) && viewer != null) viewer.ServerUrl = saved;
            _urlField = viewer != null ? viewer.ServerUrl : "";
        }

        private static float Scale => Screen.dpi > 0 ? Mathf.Max(1f, Screen.dpi / 160f) : 1f;

        private void OnGUI()
        {
            if (viewer == null) return;
            float s = Scale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float width = Mathf.Min(420f, Screen.width / s - 20f);

            var platformHud = viewer.Platform as IPlatformHud;
            var session = viewer.Session;
            var region = session.RegionInfo;

            GUILayout.BeginArea(new Rect(10, 10, width, Screen.height / s - 20f));
            GUILayout.BeginVertical(GUI.skin.box);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>AR Table</b> ({viewer.Platform?.DisplayName}) - {viewer.Status}", RichLabel());
            if (GUILayout.Button(_expanded ? "Hide" : "More", GUILayout.Width(60))) _expanded = !_expanded;
            GUILayout.EndHorizontal();

            if (platformHud?.Hint != null)
                GUILayout.Label($"<b>{platformHud.Hint}</b>", RichLabel());
            if (platformHud?.ActionLabel != null && GUILayout.Button(platformHud.ActionLabel, GUILayout.Height(36)))
                platformHud.OnAction();

            if (_expanded)
            {
                GUILayout.Label("Server address (the Minecraft PC):");
                GUILayout.BeginHorizontal();
                _urlField = GUILayout.TextField(_urlField ?? "", GUILayout.Height(30));
                if (GUILayout.Button("Connect", GUILayout.Width(80), GUILayout.Height(30)))
                {
                    string url = ServerAddress.Normalise(_urlField);
                    _urlField = url;
                    viewer.ServerUrl = url;
                    PlayerPrefs.SetString(UrlPrefKey, url);
                    PlayerPrefs.Save();
                }
                GUILayout.EndHorizontal();

                if (region != null)
                {
                    GUILayout.Label($"Region {region.Region}\n{region.Dimension}\n" +
                                    $"Sections {session.SectionsReceived}/{region.SectionCount}, meshes {viewer.MeshCount}, triangles {viewer.TriangleCount}, players {viewer.PlayerCount}");
                }
                if (session.LastError != null)
                    GUILayout.Label("Last error: " + session.LastError);
                if (platformHud?.Controls != null)
                    GUILayout.Label(platformHud.Controls);
            }

            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint)
            {
                Rect r = GUILayoutUtility.GetLastRect();
                _panelRect = new Rect((10 + r.x) * s, (10 + r.y) * s, r.width * s, r.height * s);
            }
            GUILayout.EndArea();
            GUI.matrix = Matrix4x4.identity;
        }

        private static GUIStyle _rich;

        private static GUIStyle RichLabel()
        {
            if (_rich == null) _rich = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            return _rich;
        }
    }
}
