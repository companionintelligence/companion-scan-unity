using System;
using System.IO;
using CompanionScan.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;

namespace CompanionScan.Tests.Editor
{
    /// <summary>The CV server requires a bearer token on every route; the app sends the one entered in-headset.</summary>
    public class ServerApiTokenTests
    {
        private const string ServerConfigAssetPath = "Assets/CompanionScan/Resources/ServerConfig.asset";

        private string _savedUrl, _savedEnvUrl;
        private bool _hadToken;
        private string _savedToken;
        private string _savedEnv;
        private ServerConfig _config;

        [SetUp]
        public void SetUp()
        {
            _savedUrl = PlayerPrefs.GetString(ServerConfig.PlayerPrefsBaseUrlKey, null);
            if (!PlayerPrefs.HasKey(ServerConfig.PlayerPrefsBaseUrlKey)) _savedUrl = null;
            PlayerPrefs.DeleteKey(ServerConfig.PlayerPrefsBaseUrlKey);
            _savedEnvUrl = Environment.GetEnvironmentVariable(ServerConfig.EditorServerUrlEnvVar);
            Environment.SetEnvironmentVariable(ServerConfig.EditorServerUrlEnvVar, ServerConfig.ExampleUrl);
            _hadToken = PlayerPrefs.HasKey(ServerConfig.PlayerPrefsApiTokenKey);
            _savedToken = PlayerPrefs.GetString(ServerConfig.PlayerPrefsApiTokenKey, string.Empty);
            PlayerPrefs.DeleteKey(ServerConfig.PlayerPrefsApiTokenKey);

            _savedEnv = Environment.GetEnvironmentVariable(ServerConfig.EditorApiTokenEnvVar);
            Environment.SetEnvironmentVariable(ServerConfig.EditorApiTokenEnvVar, null);

            _config = ScriptableObject.CreateInstance<ServerConfig>();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_config);

            Environment.SetEnvironmentVariable(ServerConfig.EditorServerUrlEnvVar, _savedEnvUrl);
            if (_savedUrl == null) PlayerPrefs.DeleteKey(ServerConfig.PlayerPrefsBaseUrlKey);
            else PlayerPrefs.SetString(ServerConfig.PlayerPrefsBaseUrlKey, _savedUrl);
            if (_hadToken)
            {
                PlayerPrefs.SetString(ServerConfig.PlayerPrefsApiTokenKey, _savedToken);
            }
            else
            {
                PlayerPrefs.DeleteKey(ServerConfig.PlayerPrefsApiTokenKey);
            }

            PlayerPrefs.Save();
            Environment.SetEnvironmentVariable(ServerConfig.EditorApiTokenEnvVar, _savedEnv);
        }

        [Test]
        public void NoTokenByDefault_AndNoHeaderIsSent()
        {
            Assert.AreEqual(string.Empty, _config.ResolveApiToken());
            Assert.IsFalse(_config.HasApiToken);

            using var request = new UnityWebRequest("https://cv.example.com/v1/detect", "POST");
            _config.ApplyAuthorization(request);
            Assert.IsNull(request.GetRequestHeader("Authorization"));
        }

        [Test]
        public void SavedToken_IsSentAsBearer()
        {
            _config.SaveApiTokenOverride("  token-from-headset  ");

            Assert.AreEqual("token-from-headset", _config.ResolveApiToken());
            using var request = new UnityWebRequest("https://cv.example.com/v1/detect", "POST");
            _config.ApplyAuthorization(request);
            Assert.AreEqual("Bearer token-from-headset", request.GetRequestHeader("Authorization"));
        }

        [Test]
        public void EmptyToken_RemovesTheOverride()
        {
            _config.SaveApiTokenOverride("token-from-headset");
            _config.SaveApiTokenOverride("   ");

            Assert.IsFalse(PlayerPrefs.HasKey(ServerConfig.PlayerPrefsApiTokenKey));
            Assert.IsFalse(_config.HasApiToken);
        }

        [Test]
        public void EditorEnvironmentVariable_IsUsedWhenNothingIsSaved()
        {
            Environment.SetEnvironmentVariable(ServerConfig.EditorApiTokenEnvVar, "token-from-env");
            Assert.AreEqual("token-from-env", _config.ResolveApiToken());

            _config.SaveApiTokenOverride("token-from-headset");
            Assert.AreEqual("token-from-headset", _config.ResolveApiToken());
        }

        [Test]
        public void NoTokenFollowsAChangeOfServerOrRedirect()
        {
            PlayerPrefs.SetString(ServerConfig.PlayerPrefsApiTokenKey, "legacy");
            Assert.IsFalse(_config.HasApiToken);
            Assert.IsFalse(PlayerPrefs.HasKey(ServerConfig.PlayerPrefsApiTokenKey));
            _config.SaveApiTokenOverride("first");
            Assert.IsFalse(PlayerPrefs.HasKey(ServerConfig.PlayerPrefsApiTokenKey));
            using var other = new UnityWebRequest("https://other.example/v1/detect", "POST");
            Assert.Throws<InvalidOperationException>(() => _config.ApplyAuthorization(other));
            Assert.IsNull(other.GetRequestHeader("Authorization"));
            Assert.AreEqual(0, other.redirectLimit);
            int version = _config.SessionVersion;
            _config.SaveBaseUrlOverride("https://other.example");
            Assert.IsFalse(_config.HasApiToken);
            _config.SaveBaseUrlOverride(ServerConfig.ExampleUrl);
            Assert.IsFalse(_config.IsCurrent(ServerConfig.ExampleUrl, version));
            Assert.IsFalse(_config.HasApiToken);
        }

        [Test]
        public void ShippedAsset_HoldsNoToken()
        {
            // Runtime credentials are never serialized.
            StringAssert.DoesNotContain("token", File.ReadAllText(ServerConfigAssetPath).ToLowerInvariant());
        }

        [Test]
        public void AuthFailures_ExplainWhatToDo()
        {
            StringAssert.Contains("API token", ServerConfig.DescribeServerError(401, "HTTP/1.1 401 Unauthorized"));
            StringAssert.Contains("CV_SERVER_API_TOKEN", ServerConfig.DescribeServerError(503, "HTTP/1.1 503"));
            StringAssert.Contains("(500)", ServerConfig.DescribeServerError(500, "HTTP/1.1 500"));
        }
    }
}
