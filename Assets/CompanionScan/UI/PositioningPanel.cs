using TMPro;
using UnityEngine;
using UnityEngine.UI;
using CompanionScan.Mapping;

namespace CompanionScan.UI
{
    /// <summary>World-locked location editor with a live room minimap and address metadata.</summary>
    public sealed class PositioningPanel : MonoBehaviour
    {
        private const float PanelWidth = 900f;
        private const float PanelHeight = 900f;
        private const string AddressHint = "R stick move    X < point    B > point    A save    Y address";
        private const float PointMoveMetresPerSecond = 1.5f;
        private const float PointNudgeMetres = 0.25f;
        private const float PointMoveLimitMetres = 3.5f;

        private HeadsetPanel _panel;
        private MinimapGraphic _map;
        private TMP_Text _addressText;
        private TMP_Text _statusText;
        private TouchScreenKeyboard _keyboard;
        private BoundaryProvider _boundaryProvider;
        private SpatialPinManager _pinManager;
        private bool _isOpen;
        private Vector2 _targetPositionXZ;
        private bool _hasTarget;
        private bool _pointDirty;
        private float _nextMapRefresh;

        public static PositioningPanel Active { get; private set; }
        public bool IsOpen => _isOpen;

        public void SetSources(BoundaryProvider boundaryProvider, SpatialPinManager pinManager)
        {
            _boundaryProvider = boundaryProvider;
            _pinManager = pinManager;
            if (_map != null)
            {
                _map.SetSources(_boundaryProvider, _pinManager, Camera.main != null ? Camera.main.transform : null);
            }
        }

        private void OnEnable()
        {
            Active = this;
        }

        private void OnDisable()
        {
            if (Active == this)
            {
                Active = null;
            }

            CloseKeyboard();
        }

        private void OnDestroy()
        {
            _panel?.Destroy();
        }

        private void Update()
        {
            PollKeyboard();
            if (!_isOpen)
            {
                return;
            }

            if (_keyboard == null)
            {
                _panel?.KeepInView();
            }

            if (Time.unscaledTime >= _nextMapRefresh)
            {
                _nextMapRefresh = Time.unscaledTime + 0.25f;
                RefreshMap();
            }
        }

        public void Open()
        {
            EnsurePanel();
            _isOpen = true;
            if (LocationMetadata.HasPosition)
            {
                _targetPositionXZ = LocationMetadata.PositionXZ;
                _pointDirty = false;
            }
            else
            {
                var viewer = Camera.main != null ? Camera.main.transform : null;
                _targetPositionXZ = viewer != null ? new Vector2(viewer.position.x, viewer.position.z) : Vector2.zero;
                _pointDirty = true;
            }
            _hasTarget = true;
            RefreshAddress();
            RefreshPointStatus();
            _panel.Show();
            RefreshMap();
        }

        public void Close()
        {
            CloseKeyboard();
            _isOpen = false;
            _panel?.Hide();
        }

        public void Toggle()
        {
            if (_isOpen) Close(); else Open();
        }

        public void NudgePointLeft()
        {
            MovePoint(new Vector2(-PointNudgeMetres, 0f));
        }

        public void NudgePointRight()
        {
            MovePoint(new Vector2(PointNudgeMetres, 0f));
        }

        public void MoveCrosshair(Vector2 input, float deltaTime)
        {
            if (_keyboard != null || input.sqrMagnitude < 0.04f)
            {
                return;
            }

            MovePoint(input.normalized * Mathf.Min(1f, input.magnitude) * PointMoveMetresPerSecond * deltaTime);
        }

        private void MovePoint(Vector2 delta)
        {
            if (_keyboard != null)
            {
                return;
            }

            bool alreadyDirty = _pointDirty;
            _targetPositionXZ += delta;
            var viewer = Camera.main != null ? Camera.main.transform : null;
            Vector2 origin = viewer != null ? new Vector2(viewer.position.x, viewer.position.z) : Vector2.zero;
            Vector2 offset = Vector2.ClampMagnitude(_targetPositionXZ - origin, PointMoveLimitMetres);
            _targetPositionXZ = origin + offset;
            _pointDirty = true;
            if (!alreadyDirty)
            {
                RefreshPointStatus();
            }
            RefreshMap();
        }

        public void SavePoint()
        {
            if (_keyboard != null)
            {
                return;
            }

            LocationMetadata.SavePosition(_targetPositionXZ);
            _pointDirty = false;
            RefreshPointStatus();
            RefreshMap();
        }

        public void EditAddress()
        {
            if (!TouchScreenKeyboard.isSupported)
            {
                _statusText.text = "The system keyboard is unavailable on this device.";
                return;
            }

            CloseKeyboard();
            _keyboard = TouchScreenKeyboard.Open(LocationMetadata.Address, TouchScreenKeyboardType.Default,
                false, false, false, false, "Street address or place");
            _statusText.text = "Address goes into this scan's map exports and is forgotten when the app closes.";
        }

        private void PollKeyboard()
        {
            if (_keyboard == null)
            {
                return;
            }

            if (_keyboard.status == TouchScreenKeyboard.Status.Visible)
            {
                _addressText.text = DisplayAddress(_keyboard.text);
                return;
            }

            if (_keyboard.status == TouchScreenKeyboard.Status.Done)
            {
                LocationMetadata.SaveAddress(_keyboard.text);
                _keyboard = null;
                RefreshAddress();
                _statusText.text = string.IsNullOrWhiteSpace(LocationMetadata.Address)
                    ? "Address cleared."
                    : "Address saved with this scan's map exports.";
            }
            else if (_keyboard.status == TouchScreenKeyboard.Status.Canceled ||
                     _keyboard.status == TouchScreenKeyboard.Status.LostFocus)
            {
                _keyboard = null;
                RefreshAddress();
                _statusText.text = "Address edit cancelled.";
            }
        }

        private void CloseKeyboard()
        {
            if (_keyboard != null)
            {
                if (_keyboard.active)
                {
                    _keyboard.active = false;
                }

                _keyboard = null;
            }
        }

        private void RefreshAddress()
        {
            if (_addressText != null)
            {
                _addressText.text = DisplayAddress(LocationMetadata.Address);
            }
        }

        private static string DisplayAddress(string address)
        {
            return string.IsNullOrWhiteSpace(address) ? "Address: not set (Y to add)" : "Address: " + address.Trim();
        }

        private void RefreshMap()
        {
            if (_map == null)
            {
                return;
            }

            var viewer = Camera.main != null ? Camera.main.transform : null;
            _map.SetSources(_boundaryProvider, _pinManager, viewer);
            _map.SetTargetPosition(_targetPositionXZ, _hasTarget);
        }

        private void RefreshPointStatus()
        {
            if (_statusText == null)
            {
                return;
            }

            _statusText.text = _pointDirty
                ? "White crosshair: export point. Blue dot: headset. A saves; teal shows room/pin outline."
                : $"Map point saved (X {_targetPositionXZ.x:F1}, Z {_targetPositionXZ.y:F1} m). Orange dots are scans.";
        }

        private void EnsurePanel()
        {
            if (_panel != null)
            {
                return;
            }

            _panel = new HeadsetPanel("ScanPositioningPanel", PanelWidth, PanelHeight, 0.0008f, 1.0f,
                new Color(0.035f, 0.055f, 0.08f, 0.97f));
            _panel.AddText("Title", "Positioning", 42f, 54f, FontStyles.Bold, Color.white);
            var mapSlot = _panel.AddContentSlot("Minimap", 590f);
            _map = mapSlot.gameObject.AddComponent<MinimapGraphic>();
            _map.color = Color.white;
            _map.raycastTarget = false;
            _addressText = _panel.AddText("Address", string.Empty, 30f, 42f, FontStyles.Normal, Color.white,
                richText: false);
            _statusText = _panel.AddText("MapStatus", string.Empty, 24f, 48f, FontStyles.Normal, Color.white, wrap: true);
            _panel.AddText("Controls", AddressHint, 22f, 36f, FontStyles.Normal, new Color(0.72f, 0.83f, 0.9f, 1f));
            RefreshAddress();
            RefreshMap();
        }
    }
}
