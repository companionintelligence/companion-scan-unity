using NUnit.Framework;
using UnityEditor;

namespace CompanionScan.Tests.Editor
{
    /// <summary>
    /// The Keychain plugin that saves the sign-in on iOS. The Editor cannot call it, so this only
    /// checks that an iOS player gets it, built with ARC, and that no other target does.
    /// </summary>
    public class IosSecureStorePluginTests
    {
        private const string PluginPath = "Assets/Plugins/iOS/CompanionSecureStore.m";

        [Test]
        public void TheKeychainPlugin_IsBuiltIntoIosPlayersOnly_WithArc()
        {
            var plugin = AssetImporter.GetAtPath(PluginPath) as PluginImporter;
            Assert.IsNotNull(plugin, PluginPath + " is missing or is not imported as a plugin");

            Assert.IsFalse(plugin.GetCompatibleWithAnyPlatform());
            Assert.IsFalse(plugin.GetCompatibleWithEditor());
            Assert.IsFalse(plugin.GetCompatibleWithPlatform(BuildTarget.Android));
            Assert.IsTrue(plugin.GetCompatibleWithPlatform(BuildTarget.iOS));
            StringAssert.Contains("-fobjc-arc", plugin.GetPlatformData(BuildTarget.iOS, "CompileFlags"));
        }
    }
}
