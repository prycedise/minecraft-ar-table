using System;
using System.Collections.Generic;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using ArTable.Viewer.Platform;
using UnityEngine;

namespace ArTable.Viewer
{
    /// <summary>
    /// The HUD for headsets, where screen-space GUI is not visible: a small panel in the world
    /// (usually above the left controller) with the status, the platform hint and buttons. The platform
    /// layer feeds it a pointer ray each frame through <see cref="Point"/>. The server address is typed on
    /// a number pad on the panel (the system keyboard hides what is typed), and remembered like the phone HUD.
    /// </summary>
    public sealed class WorldSpaceHud : MonoBehaviour
    {
        private const string UrlPrefKey = "artable.serverUrl";
        private const string TokenPrefKey = "artable.viewerToken";
        private const float Width = 0.24f;          // metres
        private const float LineHeight = 0.0088f; // TextMesh line at fontSize 48, characterSize 0.0016
        private const float ButtonHeight = 0.026f;
        private const float Gap = 0.005f;
        private const float Margin = 0.008f;

        [SerializeField] private RegionViewer viewer;
        [Tooltip("What the panel follows, e.g. the left controller. Floats in front of the camera if empty.")]
        [SerializeField] private Transform follow;
        [SerializeField] private Vector3 followOffset = new Vector3(0f, 0.09f, 0.03f);
        [SerializeField] private Material textMaterial;
        [SerializeField] private Material panelMaterial;

        [Header("Wrist menu")]
        [Tooltip("Left hand grip pose. If set, the panel only shows while that palm faces the eyes. Empty: always shown.")]
        [SerializeField] private Transform palm;
        [Tooltip("Palm normal in the grip pose's local space. OpenXR: +X points out of the left palm.")]
        [SerializeField] private Vector3 palmNormal = Vector3.right;
        [SerializeField, Range(-1f, 1f)] private float showAbove = 0.5f;
        [SerializeField, Range(-1f, 1f)] private float hideBelow = 0.25f;
        private bool _palmUp;

        private readonly List<Button> _buttons = new List<Button>();
        private TextMesh _text;
        private Transform _panel;
        private TouchScreenKeyboard _keyboard;
        private Button _hovered;
        private bool _editing;     // the number pad is showing
        private string _draft = "";
        private bool _editingPassword; // the pad is filling in the password, not the address

        private enum Page { Main, Pad, Area, Follow }

        private bool _areaOpen;    // the area page is showing
        private bool _followOpen;  // the follow list is showing (over the area page)
        private int _followPage;
        private const int FollowRows = 6;
        private List<ArTable.Core.Protocol.ListedPlayer> _choices = new List<ArTable.Core.Protocol.ListedPlayer>();
        private Page CurrentPage => _editing ? Page.Pad : _areaOpen && _followOpen ? Page.Follow : _areaOpen ? Page.Area : Page.Main;

        private sealed class Button
        {
            public string Id;
            public Page Page;    // which page of the panel it is on
            public int Columns;  // buttons sharing its row
            public Transform Root;
            public BoxCollider Collider;
            public TextMesh Label;
            public Renderer Background;
            public Action OnPress;
        }

        public Transform Follow { get => follow; set => follow = value; }

        private void Start()
        {
            if (viewer == null) viewer = FindAnyObjectByType<RegionViewer>();
            string saved = PlayerPrefs.GetString(UrlPrefKey, "");
            if (!string.IsNullOrEmpty(saved) && viewer != null) viewer.ServerUrl = saved;
            if (viewer != null) viewer.Token = PlayerPrefs.GetString(TokenPrefKey, "");
            Build();
        }

        /// <summary>
        /// Called by the platform layer with its pointer ray. Returns true if the ray is on the panel, in
        /// which case <paramref name="pressed"/> (the select button went down this frame) presses a button
        /// and the platform should not use the press itself.
        /// </summary>
        public bool Point(Ray ray, bool pressed, out float distance)
        {
            distance = 0f;
            _hovered = null;
            _hotbar?.ClearHover();
            // the inventory floats on its own and stays open while the wrist menu is hidden
            if (_inventory != null && _inventory.Point(ray, pressed, out distance)) return true;
            if (_panel == null || !_panel.gameObject.activeInHierarchy) return false;

            float slotDistance = 0f;
            int slot = _hotbar != null ? _hotbar.HitTest(ray, out slotDistance) : -1;
            if (slot >= 0)
            {
                distance = slotDistance;
                if (pressed)
                {
                    viewer.Tool.Hotbar.Select(slot);
                    viewer.Tool.Mode = EditTool.ToolMode.Place;
                    HotbarPrefs.Save(viewer.Tool.Hotbar);
                }
                return true;
            }

            bool onPanel = false;
            float best = float.MaxValue;
            foreach (Button b in _buttons)
            {
                if (!b.Root.gameObject.activeSelf || !b.Collider.Raycast(ray, out RaycastHit hit, 5f)) continue;
                if (hit.distance < best)
                {
                    best = hit.distance;
                    _hovered = b;
                }
            }
            if (_hovered != null)
            {
                onPanel = true;
                distance = best;
            }
            else if (_panelCollider != null && _panelCollider.Raycast(ray, out RaycastHit panelHit, 5f))
            {
                onPanel = true;
                distance = panelHit.distance;
            }

            if (pressed && _hovered != null) _hovered.OnPress?.Invoke();
            return onPanel;
        }

        private BoxCollider _panelCollider;
        private InventoryPanel _inventory;
        private WristHotbar _hotbar;

        private void Build()
        {
            _panel = new GameObject("World HUD panel").transform;
            _panel.SetParent(transform, false);

            var background = GameObject.CreatePrimitive(PrimitiveType.Quad);
            background.name = "Background";
            Destroy(background.GetComponent<Collider>());
            background.transform.SetParent(_panel, false);
            background.GetComponent<Renderer>().sharedMaterial = panelMaterial;
            _panelCollider = _panel.gameObject.AddComponent<BoxCollider>();

            _text = CreateText(_panel, "Status", TextAnchor.UpperLeft, 0.0016f);
            _text.transform.localPosition = new Vector3(-Width / 2 + 0.008f, 0f, -0.001f);

            AddButton("action", "", () => (viewer.Platform as IPlatformHud)?.OnAction());
            AddButton("tool", "Tool", () => viewer.Tool.NextMode(), columns: 2);
            AddButton("inventory", "Inventory", () => _inventory.Toggle(), columns: 2);
            AddButton("area", "Area...", () => _areaOpen = true, columns: 2);
            AddButton("head", "Head", viewer.NextHeadStyle, columns: 2);
            _inventory = InventoryPanel.Create(viewer, textMaterial);
            _hotbar = new WristHotbar(_panel, viewer, Width - 2 * Margin);
            AddButton("server", "Server address...", StartEditing, columns: 2);
            AddButton("password", "Password...", StartPassword, columns: 2);

            foreach (string key in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0" })
                AddButton("key" + key, key, () => Type(key), page: Page.Pad, columns: 3);
            AddButton("back", "Delete", () => { if (_draft.Length > 0) _draft = _draft.Substring(0, _draft.Length - 1); }, page: Page.Pad, columns: 3);
            AddButton("clear", "Clear", () => _draft = "", page: Page.Pad, columns: 3);
            AddButton("colon", ": port", () => Type(":"), page: Page.Pad, columns: 3);
            AddButton("keyboard", "Keyboard", OpenKeyboard, page: Page.Pad, columns: 3);
            AddButton("cancel", "Cancel", () => _editing = false, page: Page.Pad, columns: 2);
            AddButton("connect", "Connect", Connect, page: Page.Pad, columns: 2);

            const int s = AreaControl.Step;
            AddButton("narrower", $"Width -{s}", () => viewer.ResizeArea(-s, 0, 0), page: Page.Area, columns: 2);
            AddButton("wider", $"Width +{s}", () => viewer.ResizeArea(s, 0, 0), page: Page.Area, columns: 2);
            AddButton("shallower", $"Depth -{s}", () => viewer.ResizeArea(0, 0, -s), page: Page.Area, columns: 2);
            AddButton("deeper", $"Depth +{s}", () => viewer.ResizeArea(0, 0, s), page: Page.Area, columns: 2);
            AddButton("lower", $"Height -{s}", () => viewer.ResizeArea(0, -s, 0), page: Page.Area, columns: 2);
            AddButton("taller", $"Height +{s}", () => viewer.ResizeArea(0, s, 0), page: Page.Area, columns: 2);
            AddButton("down", $"Down {s}", () => viewer.MoveArea(0, -s, 0), page: Page.Area, columns: 2);
            AddButton("up", $"Up {s}", () => viewer.MoveArea(0, s, 0), page: Page.Area, columns: 2);
            AddButton("lockHeight", "Height", () => viewer.LockHeight = !viewer.LockHeight, page: Page.Area);
            AddButton("follow", "Follow", () => { _followOpen = true; _followPage = 0; }, page: Page.Area);
            AddButton("default", "Default area", viewer.ResetArea, page: Page.Area, columns: 2);
            AddButton("done", "Done", () => _areaOpen = false, page: Page.Area, columns: 2);

            for (int i = 0; i < FollowRows; i++)
            {
                int row = i;
                AddButton("pick" + i, "", () => PickFollow(row), page: Page.Follow);
            }
            AddButton("followPrev", "Closer", () => _followPage = Math.Max(0, _followPage - 1), page: Page.Follow, columns: 2);
            AddButton("followNext", "Further", () => _followPage++, page: Page.Follow, columns: 2);
            AddButton("nobody", "Follow nobody", () => { viewer.Follow(null, null); _followOpen = false; }, page: Page.Follow, columns: 2);
            AddButton("followBack", "Back", () => _followOpen = false, page: Page.Follow, columns: 2);
        }

        /// <summary>The list row's text: name and distance, a marker for the one followed, or the other dimension.</summary>
        private string ChoiceLabel(int index)
        {
            if (index < 0 || index >= _choices.Count) return null;
            var p = _choices[index];
            if (!viewer.CanFollow(p))
            {
                string dim = p.Dimension;
                int colon = dim.IndexOf(':');
                return $"{p.Name}  (in {(colon >= 0 ? dim.Substring(colon + 1) : dim).Replace('_', ' ')})";
            }
            string distance = "";
            if (viewer.View is Region v)
            {
                double dx = p.X - (v.OriginX + v.SizeX / 2.0), dz = p.Z - (v.OriginZ + v.SizeZ / 2.0);
                distance = $"  {Math.Sqrt(dx * dx + dz * dz):0} blocks";
            }
            return (p.Id == viewer.FollowingId ? "> " : "") + p.Name + distance;
        }

        /// <summary>The floating head's look as the button shows it.</summary>
        private static string HeadLabel(string style) => style switch
        {
            "steve" => "Steve",
            "alex" => "Alex",
            "headset" => "VR headset",
            "camera" => "Camera",
            _ => "default",
        };

        private void PickFollow(int row)
        {
            int index = _followPage * FollowRows + row;
            if (index < 0 || index >= _choices.Count || !viewer.CanFollow(_choices[index])) return;
            viewer.Follow(_choices[index]);
            _followOpen = false;
        }

        private void StartEditing()
        {
            _draft = ServerAddress.Shorten(viewer.ServerUrl);
            _editingPassword = false;
            _editing = true;
        }

        private void StartPassword()
        {
            _draft = viewer.Token;
            _editingPassword = true;
            _editing = true;
        }

        private void Type(string s)
        {
            if (_draft.Length < 64) _draft += s;
        }

        private void Connect()
        {
            if (_editingPassword)
            {
                viewer.Token = _draft; // reconnects with the new password
                PlayerPrefs.SetString(TokenPrefKey, viewer.Token);
                PlayerPrefs.Save();
                _editing = false;
                return;
            }
            string url = ServerAddress.Normalise(_draft);
            if (url.Length == 0) return;
            viewer.ServerUrl = url;
            PlayerPrefs.SetString(UrlPrefKey, url);
            PlayerPrefs.Save();
            _editing = false;
        }

        private void AddButton(string id, string label, Action onPress, Page page = Page.Main, int columns = 1)
        {
            var root = new GameObject("Button " + id).transform;
            root.SetParent(_panel, false);
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(bg.GetComponent<Collider>());
            bg.transform.SetParent(root, false);
            float width = ButtonWidth(columns);
            bg.transform.localScale = new Vector3(width, ButtonHeight, 1f);
            var renderer = bg.GetComponent<Renderer>();
            renderer.sharedMaterial = panelMaterial;
            var collider = root.gameObject.AddComponent<BoxCollider>();
            collider.size = new Vector3(width, ButtonHeight, 0.004f);
            TextMesh text = CreateText(root, label, TextAnchor.MiddleCenter, 0.0018f);
            text.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            _buttons.Add(new Button { Id = id, Columns = columns, Root = root, Collider = collider, Label = text, Background = renderer, OnPress = onPress, Page = page });
        }

        private static float ButtonWidth(int columns) => (Width - 2 * Margin - (columns - 1) * Gap) / columns;

        private TextMesh CreateText(Transform parent, string value, TextAnchor anchor, float size)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var mesh = go.AddComponent<TextMesh>();
            mesh.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            mesh.fontSize = 48;
            mesh.characterSize = size; // line height is about fontSize * characterSize / 10
            mesh.anchor = anchor;
            mesh.alignment = anchor == TextAnchor.MiddleCenter ? TextAlignment.Center : TextAlignment.Left;
            mesh.color = Color.white;
            mesh.text = value;
            var renderer = go.GetComponent<MeshRenderer>();
            var material = textMaterial != null ? new Material(textMaterial) : new Material(Shader.Find("ArTable/WorldText"));
            material.mainTexture = mesh.font.material.mainTexture;
            renderer.sharedMaterial = material;
            return mesh;
        }

        private void OpenKeyboard()
        {
            if (_keyboard != null && _keyboard.active) return;
            _keyboard = _editingPassword
                ? TouchScreenKeyboard.Open(_draft, TouchScreenKeyboardType.Default, false, false, false, false, "Viewer password (viewerToken)")
                : TouchScreenKeyboard.Open(_draft, TouchScreenKeyboardType.URL, false, false, false, false,
                    "Minecraft PC address, e.g. 192.168.0.22");
        }

        private void LateUpdate()
        {
            if (viewer == null || _panel == null) return;
            PollKeyboard();
            bool show = ShouldShow();
            if (_panel.gameObject.activeSelf != show) _panel.gameObject.SetActive(show);
            if (!show)
            {
                _hovered = null;
                return;
            }
            Position();
            Refresh();
        }

        /// <summary>
        /// Wrist menu: shown while the left palm faces the eyes (with a little hysteresis so it does not flicker).
        /// Always shown while there is something to read first (placing the miniature) or the pad is open.
        /// </summary>
        private bool ShouldShow()
        {
            Camera cam = Camera.main;
            if (palm == null || cam == null) return true;
            Vector3 toEyes = cam.transform.position - palm.position;
            if (toEyes.sqrMagnitude < 1e-6f) return true;
            float facing = Vector3.Dot(palm.TransformDirection(palmNormal).normalized, toEyes.normalized);
            _palmUp = _palmUp ? facing > hideBelow : facing > showAbove;
            if (_palmUp) return true;
            if (_editing || (_keyboard != null && _keyboard.active)) return true;
            return (viewer.Platform as IPlatformHud)?.Hint != null;
        }

        private void PollKeyboard()
        {
            if (_keyboard == null) return;
            // the keyboard only fills in the draft; Connect on the pad uses it
            if (_keyboard.status == TouchScreenKeyboard.Status.Visible)
            {
                if (_keyboard.text != null) _draft = _keyboard.text; // live preview on the panel
            }
            else
            {
                if (_keyboard.status == TouchScreenKeyboard.Status.Done && _keyboard.text != null) _draft = _keyboard.text.Trim();
                _keyboard = null; // done, cancelled or lost focus
            }
        }

        private void Position()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 position = follow != null
                ? follow.TransformPoint(followOffset)
                : cam.transform.position + cam.transform.forward * 0.6f - cam.transform.up * 0.15f;
            // face the eyes; TextMesh reads correctly when the panel's +Z points away from the viewer
            Vector3 away = position - cam.transform.position;
            if (away.sqrMagnitude < 1e-6f) return;
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(away, Vector3.up));
        }

        private void Refresh()
        {
            var platformHud = viewer.Platform as IPlatformHud;
            var session = viewer.Session;
            var region = session.RegionInfo;
            var lines = new List<string>
            {
                $"AR Table ({viewer.Platform?.DisplayName}) - {viewer.Status}",
                viewer.ServerUrl,
            };
            if (_areaOpen && !viewer.CanMoveArea) _areaOpen = false; // e.g. reconnected without the password
            if (!_areaOpen) _followOpen = false;
            if (_followOpen) _choices = viewer.FollowChoices();
            int pages = Math.Max(1, (_choices.Count + FollowRows - 1) / FollowRows);
            _followPage = Math.Min(_followPage, pages - 1);
            if (!_editing && _followOpen && region != null)
            {
                lines.Add("");
                lines.Add(viewer.FollowingName != null ? $"Following {viewer.FollowingName}." : "Following nobody.");
                lines.Add(_choices.Count == 0 ? "No players on the server yet."
                    : $"Players on the server, nearest first ({_followPage + 1}/{pages}):");
                lines.Add("Dragging the map stops following.");
            }
            else if (!_editing && _areaOpen && region != null && viewer.View is Region r)
            {
                lines.Add("");
                lines.Add($"Area {r.SizeX} wide, {r.SizeZ} deep, {r.SizeY} tall");
                lines.Add($"from {r.OriginX} {r.OriginY} {r.OriginZ} to {r.MaxX} {r.MaxY} {r.MaxZ}");
                lines.Add($"At most {region.Area.MaxWidth} wide and deep, {region.Area.MaxHeight} tall.");
                lines.Add("To move it: Look tool, pinch the table and drag");
                lines.Add(viewer.LockHeight ? "(sideways only: the height is locked)." : "(up and down too: lift the hand to see lower).");
                lines.Add(viewer.FollowingName != null ? $"Following {viewer.FollowingName}; dragging stops it." : "Follow... keeps a player in the middle.");
            }
            else if (_editing)
            {
                lines.Add("");
                lines.Add(_editingPassword ? "Viewer password (viewerToken in config/artable.json):" : "Minecraft PC address:");
                lines.Add("> " + _draft + (Time.unscaledTime % 1f < 0.5f ? "_" : " "));
                lines.Add(_editingPassword
                    ? "Empty: watch only. Use Keyboard for letters."
                    : "Port " + ServerAddress.DefaultPort + " is added unless you type one.");
            }
            else if (region != null)
            {
                int players = session.Players.Count;
                lines.Add($"Area {viewer.View}  {session.SectionsReceived}/{region.SectionCount} sections, " +
                          (players == 1 ? "1 player" : $"{players} players"));
                if (viewer.LastPose is DevicePose pose)
                    lines.Add($"You (head) at {pose.X:0} {pose.Y:0} {pose.Z:0}, {pose.HeadSize:0.#} blocks");
                string target = viewer.Target is BlockHit hit
                    ? $"{EditTool.Label(session.World.GetState(hit.X, hit.Y, hit.Z))} at {hit.X} {hit.Y} {hit.Z}"
                    : "nothing";
                lines.Add(viewer.Token.Length == 0
                    ? $"Pointing at {target}. No password: watch only."
                    : $"Pointing at {target}.");
            }
            if (session.LastError != null) lines.Add("Error: " + Shorten(session.LastError, 60));
            if (CurrentPage == Page.Main && platformHud?.Hint != null)
            {
                lines.Add("");
                lines.AddRange(Wrap(platformHud.Hint, 44));
            }
            if (CurrentPage == Page.Main && platformHud?.Controls != null)
            {
                lines.Add("");
                lines.AddRange(Wrap(platformHud.Controls, 48));
            }
            _text.text = string.Join("\n", lines);

            // layout: text block, then buttons, top to bottom
            float textHeight = lines.Count * LineHeight;
            float top = Margin;
            _text.transform.localPosition = new Vector3(-Width / 2 + Margin, -top, -0.001f);
            float y = -top - textHeight - 0.006f;
            int column = 0;
            foreach (Button b in _buttons)
            {
                string label = b.Id switch
                {
                    "action" => platformHud?.ActionLabel,
                    "tool" => "Tool: " + viewer.Tool.Mode,
                    "inventory" => _inventory != null && _inventory.IsOpen ? "Close inventory" : "Inventory",
                    "colon" => _editingPassword ? null : ": port",
                    "connect" => _editingPassword ? "Save" : "Connect",
                    "area" => viewer.CanMoveArea ? "Area..." : null,
                    "head" => "Head: " + HeadLabel(viewer.HeadStyle),
                    "lockHeight" => viewer.LockHeight ? "Height: locked" : "Height: free",
                    "follow" => "Follow: " + (viewer.FollowingName ?? "nobody") + "...",
                    "followPrev" => _followPage > 0 ? "Closer" : null,
                    "followNext" => (_followPage + 1) * FollowRows < _choices.Count ? "Further" : null,
                    "nobody" => viewer.FollowingName != null ? "Follow nobody" : null,
                    _ when b.Id.StartsWith("pick") => ChoiceLabel(_followPage * FollowRows + (b.Id[4] - '0')),
                    _ => b.Label.text,
                };
                bool visible = b.Page == CurrentPage && !string.IsNullOrEmpty(label);
                b.Root.gameObject.SetActive(visible);
                if (!visible) continue;
                b.Label.text = label;
                // buttons fill rows left to right; a button with a different column count starts a new row
                if (column > 0 && (column >= b.Columns || b.Columns != _lastColumns))
                {
                    y -= ButtonHeight + Gap;
                    column = 0;
                }
                float w = ButtonWidth(b.Columns);
                float x = -Width / 2 + Margin + w / 2 + column * (w + Gap);
                b.Root.localPosition = new Vector3(x, y - ButtonHeight / 2, -0.0005f);
                SetColor(b.Background, b == _hovered ? new Color(0.25f, 0.55f, 0.95f, 0.95f) : new Color(0.2f, 0.22f, 0.27f, 0.95f));
                _lastColumns = b.Columns;
                column++;
            }
            if (column > 0) y -= ButtonHeight + Gap;

            // the hotbar under the buttons, like the bottom of the game's screen
            if (_hotbar != null)
            {
                bool showHotbar = CurrentPage == Page.Main;
                _hotbar.Root.gameObject.SetActive(showHotbar);
                if (showHotbar)
                {
                    _hotbar.Root.localPosition = new Vector3(-Width / 2 + Margin, y, -0.0005f);
                    _hotbar.Refresh();
                    y -= _hotbar.Height + Gap;
                }
            }
            float height = -y + 0.004f;

            // the panel's bottom edge is at the follow point; background and collider cover everything
            Transform bg = _panel.Find("Background");
            SetColor(bg.GetComponent<Renderer>(), new Color(0.08f, 0.09f, 0.12f, 0.85f));
            bg.localScale = new Vector3(Width, height, 1f);
            bg.localPosition = new Vector3(0f, -height / 2, 0f);
            _panelCollider.size = new Vector3(Width, height, 0.004f);
            _panelCollider.center = new Vector3(0f, -height / 2, 0f);
            _panel.localPosition = new Vector3(0f, height, 0f);
        }

        private int _lastColumns;
        private MaterialPropertyBlock _block;

        private void SetColor(Renderer r, Color c)
        {
            if (_block == null) _block = new MaterialPropertyBlock();
            _block.SetColor("_Color", c);
            r.SetPropertyBlock(_block);
        }

        private static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 3) + "...";

        private static IEnumerable<string> Wrap(string text, int width)
        {
            foreach (string paragraph in text.Split('\n'))
            {
                string line = "";
                foreach (string word in paragraph.Split(' '))
                {
                    if (line.Length > 0 && line.Length + 1 + word.Length > width)
                    {
                        yield return line;
                        line = word;
                    }
                    else line = line.Length == 0 ? word : line + " " + word;
                }
                yield return line;
            }
        }
    }
}
