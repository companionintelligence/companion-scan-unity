using UnityEngine;

namespace CompanionScan.Mapping
{
    /// <summary>Optional, user-entered address attached to exported spatial maps.</summary>
    public static class LocationMetadata
    {
        private const string AddressKey = "companionScan.locationAddress";
        private static Vector2 _positionXZ;

        public static bool HasPosition { get; private set; }
        public static Vector2 PositionXZ => _positionXZ;

        public static string Address => PlayerPrefs.GetString(AddressKey, string.Empty);

        public static void SaveAddress(string address)
        {
            var value = (address ?? string.Empty).Trim();
            if (value.Length > 256)
            {
                value = value.Substring(0, 256);
            }

            if (string.IsNullOrEmpty(value))
            {
                PlayerPrefs.DeleteKey(AddressKey);
            }
            else
            {
                PlayerPrefs.SetString(AddressKey, value);
            }

            PlayerPrefs.Save();
        }

        /// <summary>Stores the selected map point in the current room's world XZ coordinates.</summary>
        public static void SavePosition(Vector2 positionXZ)
        {
            _positionXZ = positionXZ;
            HasPosition = true;
        }
    }
}
