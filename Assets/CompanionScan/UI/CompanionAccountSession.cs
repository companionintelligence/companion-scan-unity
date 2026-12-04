using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace CompanionScan.UI
{
    /// <summary>
    /// OIDC Authorization Code with PKCE for the Companion Intelligence Portal. Quest receives the
    /// code on a temporary loopback listener; access tokens are persisted only through the Android
    /// Keystore or the iOS Keychain (<see cref="SecureSessionStore"/>).
    /// </summary>
    public sealed class CompanionAccountSession : MonoBehaviour
    {
        private const string PortalUrl = "https://hub.ci.computer";
        private const string ClientId = "ci-meta";
        private const string Scope = "openid profile email";
        private const string StorageKey = "companionScan.oidcSession.v1";
        private const int CallbackTimeoutSeconds = 300;

        [Serializable]
        private sealed class TokenResponse
        {
            public string access_token;
            public int expires_in;
        }

        [Serializable]
        private sealed class UserInfo
        {
            public string sub;
            public string name;
            public string email;
        }

        [Serializable]
        private sealed class StoredSession
        {
            public string accessToken;
            public long expiresAtUnix;
            public string displayName;
            public string email;
        }

        private sealed class CallbackResult
        {
            public string code;
            public string state;
            public string error;
        }

        private StoredSession _session;
        private TcpListener _callbackListener;
        private Coroutine _signInCoroutine;

        public static CompanionAccountSession Active { get; private set; }
        public event Action StatusChanged;

        public bool IsSignedIn => _session != null && _session.expiresAtUnix > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public string AccountLabel => IsSignedIn
            ? (!string.IsNullOrWhiteSpace(_session.email) ? _session.email : _session.displayName)
            : string.Empty;

        public string Status { get; private set; } = "Not signed in.";

        private void Awake()
        {
            Active = this;
            LoadStoredSession();
        }

        private void Start()
        {
            if (IsSignedIn)
            {
                StartCoroutine(ValidateStoredSession());
            }
        }

        private void OnDestroy()
        {
            if (Active == this)
            {
                Active = null;
            }

            StopSignIn();
        }

        public void ToggleSignIn()
        {
            if (IsSignedIn)
            {
                SignOut();
            }
            else
            {
                SignIn();
            }
        }

        public void SignIn()
        {
            if (_signInCoroutine != null)
            {
                return;
            }

            SetStatus("Preparing secure sign-in…");
            _signInCoroutine = StartCoroutine(SignInFlow());
        }

        public void SignOut()
        {
            StopSignIn();
            _session = null;
            SecureSessionStore.Clear(StorageKey);
            SetStatus("Signed out of Companion Intelligence.");
        }

        private IEnumerator SignInFlow()
        {
            // Let StartCoroutine return before an early listener or browser error can finish the routine.
            yield return null;

            string verifier = CreateRandomToken(32);
            string state = CreateRandomToken(24);
            string challenge = CreateChallenge(verifier);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            if (!TryStartListener(listener, out int port))
            {
                SetStatus("Could not open the secure sign-in callback. Try again.");
                _signInCoroutine = null;
                yield break;
            }

            _callbackListener = listener;
            string redirectUri = $"http://127.0.0.1:{port}/callback";
            if (!TryStartCallbackTask(listener, state, out Task<CallbackResult> callbackTask))
            {
                listener.Stop();
                _callbackListener = null;
                _signInCoroutine = null;
                SetStatus("Could not open the secure sign-in callback. Try again.");
                yield break;
            }

            string authorizeUrl = PortalUrl + "/api/auth/oauth2/authorize?" + FormEncode(new Dictionary<string, string>
            {
                ["response_type"] = "code",
                ["client_id"] = ClientId,
                ["redirect_uri"] = redirectUri,
                ["scope"] = Scope,
                ["state"] = state,
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256"
            });

            SetStatus("Opening Companion Intelligence sign-in in the headset browser…");
            if (!TryOpenBrowser(authorizeUrl))
            {
                listener.Stop();
                _callbackListener = null;
                _signInCoroutine = null;
                SetStatus("Could not open the headset browser. Try again.");
                yield break;
            }

            try
            {
                float deadline = Time.realtimeSinceStartup + CallbackTimeoutSeconds;
                while (!callbackTask.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                if (!callbackTask.IsCompleted)
                {
                    SetStatus("Sign-in timed out. Reopen Settings and try again.");
                    yield break;
                }

                if (callbackTask.IsFaulted || callbackTask.IsCanceled)
                {
                    SetStatus("The sign-in callback could not be read. Try again.");
                    yield break;
                }

                CallbackResult callback = callbackTask.Result;
                if (!string.Equals(callback.state, state, StringComparison.Ordinal))
                {
                    SetStatus("Sign-in verification failed. Start again from Settings.");
                    yield break;
                }

                if (!string.IsNullOrEmpty(callback.error))
                {
                    SetStatus(callback.error == "access_denied"
                        ? "Sign-in was cancelled."
                        : "Companion Intelligence did not complete sign-in.");
                    yield break;
                }

                if (string.IsNullOrEmpty(callback.code))
                {
                    SetStatus("No sign-in code was returned. Try again.");
                    yield break;
                }

                yield return ExchangeCode(callback.code, verifier, redirectUri);
            }
            finally
            {
                listener.Stop();
                if (_callbackListener == listener)
                {
                    _callbackListener = null;
                }

                _signInCoroutine = null;
            }
        }

        private static bool TryStartListener(TcpListener listener, out int port)
        {
            port = 0;
            try
            {
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
                return port > 0;
            }
            catch
            {
                listener.Stop();
                return false;
            }
        }

        private static bool TryStartCallbackTask(TcpListener listener, string state, out Task<CallbackResult> task)
        {
            try
            {
                task = Task.Run(() => WaitForCallback(listener, state));
                task.ContinueWith(completed => { _ = completed.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                return true;
            }
            catch
            {
                task = null;
                return false;
            }
        }

        private static bool TryOpenBrowser(string url)
        {
            try
            {
                Application.OpenURL(url);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private IEnumerator ExchangeCode(string code, string verifier, string redirectUri)
        {
            var tokenForm = FormEncode(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = ClientId,
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["code_verifier"] = verifier
            });

            using (var request = CreateFormRequest(PortalUrl + "/api/auth/oauth2/token", tokenForm))
            {
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    SetStatus("Companion sign-in could not exchange the code. Start again.");
                    yield break;
                }

                TokenResponse token;
                try
                {
                    token = JsonUtility.FromJson<TokenResponse>(request.downloadHandler.text);
                }
                catch
                {
                    token = null;
                }

                if (token == null || string.IsNullOrWhiteSpace(token.access_token))
                {
                    SetStatus("Companion sign-in returned no account session. Start again.");
                    yield break;
                }

                yield return FetchIdentity(token);
            }
        }

        private IEnumerator FetchIdentity(TokenResponse token)
        {
            using (var request = UnityWebRequest.Get(PortalUrl + "/api/auth/oauth2/userinfo"))
            {
                request.timeout = 20;
                request.SetRequestHeader("Authorization", "Bearer " + token.access_token);
                request.SetRequestHeader("Accept", "application/json");
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    SetStatus("The Companion account could not be verified. Start sign-in again.");
                    yield break;
                }

                UserInfo user;
                try
                {
                    user = JsonUtility.FromJson<UserInfo>(request.downloadHandler.text);
                }
                catch
                {
                    user = null;
                }

                if (user == null || string.IsNullOrWhiteSpace(user.sub))
                {
                    SetStatus("The Companion account response was incomplete. Start again.");
                    yield break;
                }

                int lifetime = token.expires_in > 0 ? token.expires_in : 3600;
                _session = new StoredSession
                {
                    accessToken = token.access_token,
                    expiresAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + lifetime,
                    displayName = user.name ?? string.Empty,
                    email = user.email ?? string.Empty
                };

                bool saved = SecureSessionStore.Save(StorageKey, JsonUtility.ToJson(_session));
                if (!saved)
                {
                    SecureSessionStore.Clear(StorageKey);
                }
                SetStatus(saved
                    ? "Signed in as " + SafeAccountText(AccountLabel) + "."
                    : "Signed in as " + SafeAccountText(AccountLabel) + " for this app session.");
            }
        }

        private IEnumerator ValidateStoredSession()
        {
            string token = _session.accessToken;
            using (var request = UnityWebRequest.Get(PortalUrl + "/api/auth/oauth2/userinfo"))
            {
                request.timeout = 20;
                request.SetRequestHeader("Authorization", "Bearer " + token);
                request.SetRequestHeader("Accept", "application/json");
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    if (request.responseCode == 401 || request.responseCode == 403)
                    {
                        _session = null;
                        SecureSessionStore.Clear(StorageKey);
                        SetStatus("Sign-in expired. Click the left thumbstick in Settings to sign in again.");
                    }
                    else
                    {
                        SetStatus("Signed in as " + SafeAccountText(AccountLabel) + ". Account check needs a connection.");
                    }

                    yield break;
                }

                UserInfo user = null;
                try
                {
                    user = JsonUtility.FromJson<UserInfo>(request.downloadHandler.text);
                }
                catch
                {
                    // A missing display name does not invalidate an authenticated account.
                }

                if (user != null)
                {
                    _session.displayName = user.name ?? _session.displayName;
                    _session.email = user.email ?? _session.email;
                    if (!SecureSessionStore.Save(StorageKey, JsonUtility.ToJson(_session)))
                    {
                        SecureSessionStore.Clear(StorageKey);
                    }
                }

                SetStatus("Signed in as " + SafeAccountText(AccountLabel) + ".");
            }
        }

        private void LoadStoredSession()
        {
            string json = SecureSessionStore.Load(StorageKey);
            if (string.IsNullOrWhiteSpace(json))
            {
                Status = "Not signed in. Click the left thumbstick in Settings to sign in.";
                return;
            }

            try
            {
                _session = JsonUtility.FromJson<StoredSession>(json);
            }
            catch
            {
                _session = null;
            }

            if (!IsSignedIn)
            {
                _session = null;
                SecureSessionStore.Clear(StorageKey);
                Status = "Sign-in expired. Click the left thumbstick in Settings to sign in again.";
            }
            else
            {
                Status = "Checking Companion account…";
            }
        }

        private static CallbackResult WaitForCallback(TcpListener listener, string expectedState)
        {
            while (true)
            {
                using (TcpClient client = listener.AcceptTcpClient())
                using (NetworkStream stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
                {
                    client.ReceiveTimeout = 10000;
                    string requestLine = reader.ReadLine();
                    string header;
                    while (!string.IsNullOrEmpty(header = reader.ReadLine()))
                    {
                        // Consume request headers before responding; this callback uses GET only.
                    }

                    var target = ParseRequestTarget(requestLine);
                    if (target == null || target.AbsolutePath != "/callback")
                    {
                        WriteCallbackResponse(stream, 404, "Not found", "This sign-in callback is not available.");
                        continue;
                    }

                    var query = ParseQuery(target.Query);
                    string state = GetValue(query, "state");
                    if (!string.Equals(state, expectedState, StringComparison.Ordinal))
                    {
                        WriteCallbackResponse(stream, 400, "Try again", "This sign-in request did not match. Return to Companion Scan and try again.");
                        continue;
                    }

                    string code = GetValue(query, "code");
                    string error = GetValue(query, "error");
                    WriteCallbackResponse(stream, 200, "Sign-in complete", "Return to Companion Scan to continue.");
                    return new CallbackResult { code = code, state = state, error = error };
                }
            }
        }

        private static Uri ParseRequestTarget(string requestLine)
        {
            if (string.IsNullOrWhiteSpace(requestLine)) return null;
            var parts = requestLine.Split(' ');
            if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.Ordinal)) return null;
            if (!parts[1].StartsWith("/", StringComparison.Ordinal)) return null;
            return new Uri("http://127.0.0.1" + parts[1]);
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query)) return values;
            string text = query[0] == '?' ? query.Substring(1) : query;
            string[] fields = text.Split('&');
            for (int i = 0; i < fields.Length; i++)
            {
                int equals = fields[i].IndexOf('=');
                string key = equals >= 0 ? fields[i].Substring(0, equals) : fields[i];
                string value = equals >= 0 ? fields[i].Substring(equals + 1) : string.Empty;
                values[Uri.UnescapeDataString(key.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
            }

            return values;
        }

        private static string GetValue(Dictionary<string, string> values, string key)
        {
            return values.TryGetValue(key, out var value) ? value : string.Empty;
        }

        private static void WriteCallbackResponse(NetworkStream stream, int status, string title, string message)
        {
            string html = "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>" +
                          title + "</title></head><body style=\"font:20px sans-serif;max-width:34rem;margin:12vh auto;padding:1rem;background:#101923;color:#fff\"><h1>" +
                          title + "</h1><p>" + message + "</p><script>history.replaceState(null,'','/callback');</script></body></html>";
            byte[] body = Encoding.UTF8.GetBytes(html);
            byte[] header = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status} {title}\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nPragma: no-cache\r\nReferrer-Policy: no-referrer\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            stream.Write(header, 0, header.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static UnityWebRequest CreateFormRequest(string url, string form)
        {
            var request = new UnityWebRequest(url, "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(form)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 20
            };
            request.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
            request.SetRequestHeader("Accept", "application/json");
            return request;
        }

        private static string FormEncode(Dictionary<string, string> values)
        {
            var builder = new StringBuilder();
            foreach (var pair in values)
            {
                if (builder.Length > 0) builder.Append('&');
                builder.Append(Uri.EscapeDataString(pair.Key));
                builder.Append('=');
                builder.Append(Uri.EscapeDataString(pair.Value ?? string.Empty));
            }

            return builder.ToString();
        }

        private static string CreateRandomToken(int byteCount)
        {
            var bytes = new byte[byteCount];
            using (var generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(bytes);
            }

            return Base64Url(bytes);
        }

        private static string CreateChallenge(string verifier)
        {
            using (var sha = SHA256.Create())
            {
                return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            }
        }

        private static string Base64Url(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static string SafeAccountText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "Companion account";
            return value.Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private void StopSignIn()
        {
            if (_signInCoroutine != null)
            {
                StopCoroutine(_signInCoroutine);
                _signInCoroutine = null;
            }

            if (_callbackListener != null)
            {
                _callbackListener.Stop();
                _callbackListener = null;
            }
        }

        private void SetStatus(string status)
        {
            Status = status ?? string.Empty;
            StatusChanged?.Invoke();
        }
    }

    /// <summary>
    /// Stores the OIDC session encrypted: on Android with an Android Keystore AES key, on iOS in the
    /// Keychain. Other targets, the Editor included, save nothing, so a sign-in ends with the app.
    /// </summary>
    internal static class SecureSessionStore
    {
#if UNITY_IOS && !UNITY_EDITOR
        // The Keychain keeps its item when the app is deleted; PlayerPrefs does not. The session is
        // read only while this PlayerPrefs value is there, so a reinstalled app starts signed out.
        private const string InKeychain = "keychain";

        // Assets/Plugins/iOS/CompanionSecureStore.m
        [DllImport("__Internal")]
        private static extern int CompanionScanKeychainSave(string key, string value);

        [DllImport("__Internal")]
        private static extern IntPtr CompanionScanKeychainLoad(string key);

        [DllImport("__Internal")]
        private static extern void CompanionScanKeychainFree(IntPtr value);

        [DllImport("__Internal")]
        private static extern void CompanionScanKeychainDelete(string key);
#endif

        public static bool Save(string key, string value)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var store = new AndroidJavaClass("com.companionintelligence.companionscan.SecureSessionStore"))
                {
                    string encrypted = store.CallStatic<string>("encrypt", value);
                    if (string.IsNullOrEmpty(encrypted)) return false;
                    PlayerPrefs.SetString(key, encrypted);
                    PlayerPrefs.Save();
                    return true;
                }
            }
            catch
            {
                return false;
            }
#elif UNITY_IOS && !UNITY_EDITOR
            if (CompanionScanKeychainSave(key, value) == 0) return false;
            PlayerPrefs.SetString(key, InKeychain);
            PlayerPrefs.Save();
            return true;
#else
            return false;
#endif
        }

        public static string Load(string key)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string encrypted = PlayerPrefs.GetString(key, string.Empty);
            if (string.IsNullOrEmpty(encrypted)) return string.Empty;
            try
            {
                using (var store = new AndroidJavaClass("com.companionintelligence.companionscan.SecureSessionStore"))
                {
                    return store.CallStatic<string>("decrypt", encrypted) ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
#elif UNITY_IOS && !UNITY_EDITOR
            if (!PlayerPrefs.HasKey(key))
            {
                // This install saved nothing: drop what an earlier one may have left behind.
                CompanionScanKeychainDelete(key);
                return string.Empty;
            }

            IntPtr stored = CompanionScanKeychainLoad(key);
            if (stored == IntPtr.Zero) return string.Empty;
            try
            {
                return Marshal.PtrToStringUTF8(stored) ?? string.Empty;
            }
            finally
            {
                CompanionScanKeychainFree(stored);
            }
#else
            return string.Empty;
#endif
        }

        public static void Clear(string key)
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var store = new AndroidJavaClass("com.companionintelligence.companionscan.SecureSessionStore"))
                {
                    store.CallStatic("clear");
                }
            }
            catch
            {
                // Deleting the encrypted session is enough; a future sign-in can reuse the key alias.
            }
#elif UNITY_IOS && !UNITY_EDITOR
            CompanionScanKeychainDelete(key);
#endif
        }
    }
}
