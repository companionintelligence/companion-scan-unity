using UnityEngine;

namespace CompanionScan.Mapping
{
    /// <summary>
    /// Optional, user-entered location of the current scan, attached to its spatial map exports.
    /// A scan is one capture session. The address and the map point are held in memory only, and
    /// <see cref="BeginScan"/> starts the next scan without them.
    /// </summary>
    public static class LocationMetadata
    {
        // Earlier builds saved one address under this key and put it into every later export.
        private const string LegacyAddressKey = "companionScan.locationAddress";
        private static Vector2 _positionXZ;

        public static bool HasPosition { get; private set; }
        public static Vector2 PositionXZ => _positionXZ;

        public static string Address { get; private set; } = string.Empty;

        /// <summary>Forgets the earlier scan's address and map point, and deletes an address an earlier build saved.</summary>
        public static void BeginScan()
        {
            Address = string.Empty;
            _positionXZ = Vector2.zero;
            HasPosition = false;

            if (PlayerPrefs.HasKey(LegacyAddressKey))
            {
                PlayerPrefs.DeleteKey(LegacyAddressKey);
                PlayerPrefs.Save();
            }
        }

        public static void SaveAddress(string address)
        {
            var value = (address ?? string.Empty).Trim();
            if (value.Length > 256)
            {
                value = value.Substring(0, 256);
            }

            Address = value;
        }

        /// <summary>Stores the selected map point in the current room's world XZ coordinates.</summary>
        public static void SavePosition(Vector2 positionXZ)
        {
            _positionXZ = positionXZ;
            HasPosition = true;
        }
    }
}
