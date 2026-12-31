using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace EBSBrowser
{
    public enum SessionState
    {
        Unknown,   // not logged in yet / network error / cannot decide
        Alive,     // EBS confirmed the ICX session is valid
        Expired    // EBS redirected to a login page => ICX session is dead
    }

    public sealed class KeepAliveSnapshot
    {
        public SessionState State { get; set; }
        public DateTime LastCheckTime { get; set; }
        public DateTime LastAliveTime { get; set; }
        public string LastDetail { get; set; }
        public int ConsecutiveExpired { get; set; }
        public string EbsBase { get; set; }
        public bool EbsSeen { get; set; }
        public SessionState PortalState { get; set; }
        public string LastPortalDetail { get; set; }
        public bool SilentRecoveryInProgress { get; set; }
    }

    /// <summary>
    /// Tier 1 keep-alive with REAL verification and silent background SSO recovery.
    /// - Discovers the actual EBS and IAM hosts from tab navigations (no hard-coded host lock-in).
    /// - Native C# ping with full WinINet cookies, manual redirects and login-page detection.
    /// - Keeps EBS ICX, Liferay Portal, and IAM SSO TGT cookies warm on every cycle.
    /// - A hidden ExtendedWebBrowser that refreshes ICX_SESSIONS when Alive, and silently renews
    ///   expired 4-hour ICX sessions via /OA_HTML/ssologin (+ optional 1-shot DPAPI auto-login if IAM expired).
    /// </summary>
    public static class KeepAliveService
    {
        private const string DefaultEbsBase = "https://ebs.chinagasholdings.com";
        private const string DefaultIamBase = "https://iam.chinagasholdings.com";
        private const string PortalBase = "https://portal.chinagasholdings.com";
        private const string HomePath = "/OA_HTML/OA.jsp?OAFunc=OANEWHOMEPAGE";
        private const int SilentRecoveryTimeoutSeconds = 25;

        private static readonly object sync = new object();
        private static readonly HashSet<string> warnedCertHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static string ebsBase;              // discovered scheme://host[:port]
        private static string iamBase;              // discovered IAM scheme://host[:port]
        private static string configuredHomeUrl;    // user-configured portal HomeUrl
        private static Control defaultUiOwner;
        private static Func<AppConfig> configProvider;
        private static int pingRunning = 0;
        private static int consecutiveExpired = 0;
        private static bool hasEverBeenAlive = false;
        private static bool tlsConfigured = false;

        private static ExtendedWebBrowser hiddenBrowser;
        private static string hiddenHost;
        private static bool hiddenAllowSsoFlow = false;
        private static DateTime silentRecoveryStartedAt = DateTime.MinValue;
        private static System.Windows.Forms.Timer ssoWatchdogTimer;
        private static DateTime lastSsoRefreshAttempt = DateTime.MinValue;
        private static int ssoRefreshAttemptsThisEpisode = 0;
        private static int hiddenCredentialSubmitsThisEpisode = 0;

        private static SessionState state = SessionState.Unknown;
        private static DateTime lastCheckTime = DateTime.MinValue;
        private static DateTime lastAliveTime = DateTime.MinValue;
        private static string lastDetail = "尚未检测";
        private static SessionState portalState = SessionState.Unknown;
        private static string lastPortalDetail = "尚未检测";

        public static SessionState State { get { lock (sync) { return state; } } }
        public static DateTime LastCheckTime { get { lock (sync) { return lastCheckTime; } } }
        public static DateTime LastAliveTime { get { lock (sync) { return lastAliveTime; } } }
        public static string LastDetail { get { lock (sync) { return lastDetail; } } }
        public static bool EbsSeen { get { lock (sync) { return ebsBase != null; } } }

        public static bool IsSilentRecoveryInProgress
        {
            get
            {
                lock (sync)
                {
                    return hiddenAllowSsoFlow &&
                           (DateTime.Now - silentRecoveryStartedAt).TotalSeconds < (SilentRecoveryTimeoutSeconds + 3);
                }
            }
        }

        /// <summary>Number of consecutive pings that reported Expired (0 when Alive/Unknown).</summary>
        public static int ConsecutiveExpired { get { lock (sync) { return consecutiveExpired; } } }

        /// <summary>Raised on a thread-pool or UI thread whenever session / recovery state changes.</summary>
        public static event Action<SessionState, SessionState> StateChecked;

        public static string EbsBase
        {
            get { lock (sync) { return ebsBase ?? DefaultEbsBase; } }
        }

        public static void Initialize(Control owner, Func<AppConfig> cfgProvider)
        {
            lock (sync)
            {
                defaultUiOwner = owner;
                configProvider = cfgProvider;
                if (cfgProvider != null)
                {
                    AppConfig cfg = cfgProvider();
                    if (cfg != null) configuredHomeUrl = cfg.HomeUrl;
                }
            }
        }

        public static KeepAliveSnapshot GetSnapshot()
        {
            lock (sync)
            {
                bool recovering = hiddenAllowSsoFlow &&
                                  (DateTime.Now - silentRecoveryStartedAt).TotalSeconds < (SilentRecoveryTimeoutSeconds + 3);
                return new KeepAliveSnapshot
                {
                    State = state,
                    LastCheckTime = lastCheckTime,
                    LastAliveTime = lastAliveTime,
                    LastDetail = lastDetail,
                    ConsecutiveExpired = consecutiveExpired,
                    EbsBase = ebsBase ?? DefaultEbsBase,
                    EbsSeen = ebsBase != null,
                    PortalState = portalState,
                    LastPortalDetail = lastPortalDetail,
                    SilentRecoveryInProgress = recovering
                };
            }
        }

        public static void SetConfiguredHomeUrl(string homeUrl)
        {
            lock (sync)
            {
                configuredHomeUrl = homeUrl;
            }
        }

        /// <summary>
        /// Resets discovered EBS session state when the user explicitly clicks "清理会话".
        /// </summary>
        public static void ResetSessionState()
        {
            SessionState old;
            lock (sync)
            {
                old = state;
                ebsBase = null;
                hasEverBeenAlive = false;
                state = SessionState.Unknown;
                portalState = SessionState.Unknown;
                lastDetail = "会话已手动重置，等待重新进入 EBS";
                lastPortalDetail = "会话已手动重置";
                consecutiveExpired = 0;
                ssoRefreshAttemptsThisEpisode = 0;
                hiddenCredentialSubmitsThisEpisode = 0;
                hiddenAllowSsoFlow = false;
            }
            if (ssoWatchdogTimer != null) ssoWatchdogTimer.Stop();
            RaiseStateChecked(old, SessionState.Unknown);
        }

        private static AppConfig GetCurrentConfig()
        {
            Func<AppConfig> provider;
            lock (sync) { provider = configProvider; }
            try { return provider != null ? provider() : null; }
            catch { return null; }
        }

        /// <summary>
        /// Checks whether a host belongs to China Gas enterprise domains or configured portal/EBS/IAM hosts.
        /// </summary>
        public static bool IsTrustedEnterpriseHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            if (host.Equals("chinagasholdings.com", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".chinagasholdings.com", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string curEbs, curHome, curIam;
            lock (sync)
            {
                curEbs = ebsBase;
                curHome = configuredHomeUrl;
                curIam = iamBase;
            }

            Uri u;
            if (!string.IsNullOrEmpty(curEbs) && Uri.TryCreate(curEbs, UriKind.Absolute, out u) &&
                host.Equals(u.Host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(curHome) && Uri.TryCreate(curHome, UriKind.Absolute, out u) &&
                host.Equals(u.Host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(curIam) && Uri.TryCreate(curIam, UriKind.Absolute, out u) &&
                host.Equals(u.Host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Checks whether a URI is safe for credential auto-fill / auto-submit.
        /// Requires HTTPS unless the exact host matches the user's configured HTTP HomeUrl or discovered HTTP EbsBase.
        /// </summary>
        public static bool IsTrustedCredentialUri(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri) return false;
            if (!IsTrustedEnterpriseHost(uri.Host)) return false;

            if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                string curEbs, curHome;
                lock (sync)
                {
                    curEbs = ebsBase;
                    curHome = configuredHomeUrl;
                }
                Uri u;
                if (!string.IsNullOrEmpty(curHome) && Uri.TryCreate(curHome, UriKind.Absolute, out u) &&
                    string.Equals(u.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(u.Host, uri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (!string.IsNullOrEmpty(curEbs) && Uri.TryCreate(curEbs, UriKind.Absolute, out u) &&
                    string.Equals(u.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(u.Host, uri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Called for every tab navigation. Learns the real EBS and IAM scheme/host/port.
        /// </summary>
        public static void ObserveUrl(Uri u)
        {
            try
            {
                if (u == null || !(u.Scheme == "http" || u.Scheme == "https")) return;
                string path = u.AbsolutePath;
                if (path.IndexOf("/OA_HTML/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("frmservlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("/forms/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string b = u.GetLeftPart(UriPartial.Authority);
                    lock (sync)
                    {
                        if (!string.Equals(b, ebsBase, StringComparison.OrdinalIgnoreCase))
                        {
                            NativeMethods.Log("KeepAlive", "EBS host discovered: " + b + " (from " + u.GetLeftPart(UriPartial.Path) + ")");
                            ebsBase = b;
                        }
                    }
                }
                else if (u.Host.StartsWith("iam.", StringComparison.OrdinalIgnoreCase) ||
                         path.IndexOf("/idp/authCenter/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string b = u.GetLeftPart(UriPartial.Authority);
                    lock (sync)
                    {
                        if (!string.Equals(b, iamBase, StringComparison.OrdinalIgnoreCase))
                        {
                            iamBase = b;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Runs one full keep-alive cycle. Must be called on the UI thread.
        /// RefreshHiddenBrowser / silent SSO runs only AFTER PingEbs returns its fresh verdict.
        /// </summary>
        public static void RunCycle(Control uiOwner, bool allowSilentSso = false)
        {
            CheckNowAsync("timer", uiOwner, allowSilentSso);
        }

        /// <summary>
        /// Starts a background ping (ignored if one is already running).
        /// </summary>
        public static void CheckNowAsync(string reason, Control uiOwner = null, bool allowSilentSso = false)
        {
            if (Interlocked.CompareExchange(ref pingRunning, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Control owner = uiOwner;
                    if (owner == null)
                    {
                        lock (sync) { owner = defaultUiOwner; }
                    }
                    AppConfig cfg = GetCurrentConfig();
                    bool autoRescueEnabled = allowSilentSso || (cfg != null && cfg.AutoRescue);

                    SessionState old;
                    lock (sync) { old = state; }
                    string detail;
                    SessionState s = PingEbs(out detail);
                    DateTime now = DateTime.Now;
                    bool kickSilentSso = false;

                    lock (sync)
                    {
                        lastCheckTime = now;
                        lastDetail = detail;
                        if (s == SessionState.Alive)
                        {
                            hasEverBeenAlive = true;
                            lastAliveTime = now;
                            consecutiveExpired = 0;
                            ssoRefreshAttemptsThisEpisode = 0;
                            hiddenCredentialSubmitsThisEpisode = 0;
                            hiddenAllowSsoFlow = false;
                        }
                        else if (s == SessionState.Expired)
                        {
                            consecutiveExpired++;
                            if (autoRescueEnabled && ebsBase != null && !hiddenAllowSsoFlow &&
                                ssoRefreshAttemptsThisEpisode < 2 &&
                                (ssoRefreshAttemptsThisEpisode == 0 || (now - lastSsoRefreshAttempt).TotalSeconds >= 90))
                            {
                                // Reserve silent recovery slot immediately before notifying listeners so UI/SessionGuard
                                // wait calmly instead of flashing expiry warnings while background SSO runs.
                                hiddenAllowSsoFlow = true;
                                silentRecoveryStartedAt = now;
                                lastSsoRefreshAttempt = now;
                                ssoRefreshAttemptsThisEpisode++;
                                kickSilentSso = true;
                            }
                        }
                        else
                        {
                            consecutiveExpired = 0;
                        }
                        state = s;
                    }
                    NativeMethods.Log("KeepAlive", string.Format("[{0}] EBS ping => {1} ({2})", reason, s, detail));

                    string pDetail;
                    SessionState ps = PingPortal(out pDetail);
                    lock (sync)
                    {
                        portalState = ps;
                        lastPortalDetail = pDetail;
                    }

                    // Keep IAM SSO session warm whenever periodic keep-alive runs
                    if (reason == "timer")
                    {
                        TouchIamSession();
                    }

                    if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
                    {
                        try
                        {
                            if (s == SessionState.Alive && reason == "timer")
                            {
                                owner.BeginInvoke(new Action(delegate { RefreshHiddenBrowser(owner); }));
                            }
                            else if (kickSilentSso)
                            {
                                owner.BeginInvoke(new Action(delegate { StartSilentSsoOnUiThread(owner); }));
                            }
                        }
                        catch
                        {
                            if (kickSilentSso)
                            {
                                lock (sync) { hiddenAllowSsoFlow = false; }
                            }
                        }
                    }
                    else if (kickSilentSso)
                    {
                        lock (sync) { hiddenAllowSsoFlow = false; }
                    }

                    RaiseStateChecked(old, s);
                }
                catch (Exception ex)
                {
                    NativeMethods.Log("KeepAlive_Error", ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref pingRunning, 0);
                }
            });
        }

        private static void RaiseStateChecked(SessionState oldState, SessionState newState)
        {
            Action<SessionState, SessionState> h = StateChecked;
            if (h != null)
            {
                try { h(oldState, newState); } catch { }
            }
        }

        private static void PrepareTls()
        {
            lock (sync)
            {
                if (tlsConfigured) return;
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
                ServicePointManager.Expect100Continue = false;
                if (ServicePointManager.DefaultConnectionLimit < 16)
                {
                    ServicePointManager.DefaultConnectionLimit = 16;
                }
                ServicePointManager.MaxServicePointIdleTime = 30000;
                ServicePointManager.ServerCertificateValidationCallback = ValidateEnterpriseCertificate;
                tlsConfigured = true;
            }
        }

        private static bool ValidateEnterpriseCertificate(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            if (sslPolicyErrors == SslPolicyErrors.None) return true;
            HttpWebRequest req = sender as HttpWebRequest;
            if (req != null && req.Address != null && IsTrustedEnterpriseHost(req.Address.Host))
            {
                bool shouldLog = false;
                lock (warnedCertHosts)
                {
                    if (!warnedCertHosts.Contains(req.Address.Host))
                    {
                        warnedCertHosts.Add(req.Address.Host);
                        shouldLog = true;
                    }
                }
                if (shouldLog)
                {
                    NativeMethods.Log("TLS", string.Format("Accepted internal/untrusted certificate for trusted enterprise host '{0}' (errors={1}).", req.Address.Host, sslPolicyErrors));
                }
                return true;
            }
            return false;
        }

        private static bool LooksLikeLogin(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri u;
            if (Uri.TryCreate(url, UriKind.Absolute, out u))
            {
                string host = u.Host.ToLowerInvariant();
                string path = u.AbsolutePath.ToLowerInvariant();
                if (host.Contains("portal.chinagasholdings.com") && !path.Contains("oa.jsp")) return true;
                if (host.StartsWith("iam.") || host.Contains(".iam.")) return true;
                return path.Contains("appslogin") || path.Contains("appslocallogin") || path.Contains("/sso/") ||
                       path.Contains("fnd/sso") || path.Contains("login") || path.Contains("logout") ||
                       path.Contains("sessionexpired") || path.Contains("/idp/") || path.Contains("/ac/") ||
                       path.Contains("authenticate") || path.Contains("authnengine");
            }
            string raw = url.ToLowerInvariant();
            return raw.Contains("appslogin") || raw.Contains("appslocallogin") || raw.Contains("/sso/") ||
                   raw.Contains("fnd/sso") || raw.Contains("sessionexpired") || raw.Contains("/idp/") ||
                   raw.Contains("authenticate");
        }

        private static bool BodyLooksLikeLogin(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            string b = body.ToLowerInvariant();
            return b.Contains("type=\"password\"") || b.Contains("type='password'") || b.Contains("type=password") ||
                   b.Contains("appslocallogin") || b.Contains("appslogin");
        }

        /// <summary>
        /// Requests the EBS home page with the browser's own cookies and decides whether the ICX session is valid.
        /// Redirects are followed manually (max 4 hops) so a bounce to a login/SSO page is detected instead of being
        /// mistaken for "200 OK".
        /// </summary>
        public static SessionState PingEbs(out string detail)
        {
            detail = "";
            try
            {
                bool seen;
                bool everAlive;
                lock (sync)
                {
                    seen = ebsBase != null;
                    everAlive = hasEverBeenAlive;
                }

                // Avoid false morning "EBS Expired" alarms from stale persistent cookies (e.g. oracle.uix / CNZZDATA)
                // before the user has actually opened EBS or started any Oracle Forms process in this session.
                if (!seen && !everAlive && NativeMethods.GetJre6Pids().Count == 0)
                {
                    detail = "尚未打开 EBS（进入 EBS 后自动激活看护）";
                    return SessionState.Unknown;
                }

                PrepareTls();
                string url = EbsBase + HomePath + "&_ka=" + DateTime.Now.Ticks;
                string firstCookies = null;

                for (int hop = 0; hop < 5; hop++)
                {
                    Uri uri = new Uri(url);
                    // Query cookies using full path (not just "/") so path-scoped cookies (e.g. Path=/OA_HTML) are included
                    string cookies = NativeMethods.GetCookies(uri.GetLeftPart(UriPartial.Path));
                    if (string.IsNullOrEmpty(cookies))
                    {
                        cookies = NativeMethods.GetCookies(uri.GetLeftPart(UriPartial.Authority) + "/");
                    }
                    if (hop == 0)
                    {
                        firstCookies = cookies;
                        if (string.IsNullOrEmpty(cookies))
                        {
                            detail = "无 EBS Cookie（尚未登录 EBS）host=" + uri.Host;
                            return SessionState.Unknown;
                        }
                    }

                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uri);
                    req.Method = "GET";
                    req.AllowAutoRedirect = false;
                    req.KeepAlive = false;
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; WOW64; Trident/7.0; rv:11.0) like Gecko";
                    req.Accept = "text/html, */*";
                    req.Timeout = 15000;
                    req.ReadWriteTimeout = 15000;
                    if (!string.IsNullOrEmpty(cookies)) req.Headers.Add("Cookie", cookies);

                    HttpWebResponse resp;
                    try
                    {
                        resp = (HttpWebResponse)req.GetResponse();
                    }
                    catch (WebException wex)
                    {
                        resp = wex.Response as HttpWebResponse;
                        if (resp == null)
                        {
                            detail = "网络错误: " + wex.Status + " " + wex.Message;
                            return SessionState.Unknown;
                        }
                    }

                    using (resp)
                    {
                        int code = (int)resp.StatusCode;
                        string location = resp.Headers["Location"];
                        if (code >= 300 && code < 400 && !string.IsNullOrEmpty(location))
                        {
                            string next = new Uri(uri, location).ToString();
                            if (LooksLikeLogin(next))
                            {
                                detail = string.Format("HTTP {0} -> 登录页 {1} | cookies={2}", code, Trim(next), NativeMethods.CookieNames(firstCookies));
                                return SessionState.Expired;
                            }
                            url = next;
                            continue;
                        }
                        if (code == 401 || code == 403)
                        {
                            detail = "HTTP " + code + " 未授权";
                            return SessionState.Expired;
                        }
                        if (code != 200)
                        {
                            detail = "HTTP " + code;
                            return SessionState.Unknown;
                        }

                        string body = ReadHead(resp, 128 * 1024);
                        if (LooksLikeLogin(resp.ResponseUri.ToString()) && resp.ResponseUri.AbsolutePath.IndexOf("OA.jsp", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            detail = "落在登录页 " + Trim(resp.ResponseUri.ToString());
                            return SessionState.Expired;
                        }
                        if (BodyLooksLikeLogin(body))
                        {
                            detail = "返回内容为登录表单 " + Trim(resp.ResponseUri.ToString());
                            return SessionState.Expired;
                        }
                        detail = string.Format("HTTP 200 {0}B hops={1} | cookies={2}", body.Length, hop, NativeMethods.CookieNames(firstCookies));
                        return SessionState.Alive;
                    }
                }
                detail = "重定向次数过多";
                return SessionState.Unknown;
            }
            catch (Exception ex)
            {
                detail = "异常: " + ex.Message;
                return SessionState.Unknown;
            }
        }

        private static SessionState PingPortal(out string detail)
        {
            detail = "未检测到门户 Cookie";
            try
            {
                PrepareTls();
                string portalUrl = PortalBase + "/group/frontend";
                string curHome;
                lock (sync) { curHome = configuredHomeUrl; }
                Uri hu;
                if (!string.IsNullOrEmpty(curHome) && Uri.TryCreate(curHome, UriKind.Absolute, out hu) &&
                    (hu.Scheme == Uri.UriSchemeHttp || hu.Scheme == Uri.UriSchemeHttps))
                {
                    portalUrl = hu.GetLeftPart(UriPartial.Path);
                }

                string url = portalUrl;
                string firstCookies = null;
                for (int hop = 0; hop < 4; hop++)
                {
                    Uri pu = new Uri(url);
                    string cookies = NativeMethods.GetCookies(pu.GetLeftPart(UriPartial.Path));
                    if (string.IsNullOrEmpty(cookies))
                    {
                        cookies = NativeMethods.GetCookies(pu.GetLeftPart(UriPartial.Authority) + "/");
                    }
                    if (hop == 0)
                    {
                        firstCookies = cookies;
                        if (string.IsNullOrEmpty(cookies))
                        {
                            return SessionState.Unknown;
                        }
                    }

                    string sep = url.Contains("?") ? "&" : "?";
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url + sep + "_ka=" + DateTime.Now.Ticks);
                    req.Method = "GET";
                    req.AllowAutoRedirect = false;
                    req.KeepAlive = false;
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; WOW64; Trident/7.0; rv:11.0) like Gecko";
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    if (!string.IsNullOrEmpty(cookies)) req.Headers.Add("Cookie", cookies);

                    HttpWebResponse resp;
                    try { resp = (HttpWebResponse)req.GetResponse(); }
                    catch (WebException wex) { resp = wex.Response as HttpWebResponse; }
                    if (resp == null)
                    {
                        detail = "门户网络无响应";
                        return SessionState.Unknown;
                    }

                    using (resp)
                    {
                        int code = (int)resp.StatusCode;
                        string location = resp.Headers["Location"] ?? "";
                        if (code >= 300 && code < 400 && !string.IsNullOrEmpty(location))
                        {
                            string next = new Uri(pu, location).ToString();
                            string nl = next.ToLowerInvariant();
                            if (nl.Contains("iam.") || nl.Contains("/login") || nl.Contains("/ac/") || nl.Contains("authenticate"))
                            {
                                detail = string.Format("HTTP {0} -> 门户登录页 {1}", code, Trim(next));
                                NativeMethods.Log("KeepAlive", "Portal ping => Expired (" + detail + ")");
                                return SessionState.Expired;
                            }
                            url = next;
                            continue;
                        }
                        if (code == 401 || code == 403)
                        {
                            detail = "HTTP " + code;
                            return SessionState.Expired;
                        }
                        if (code != 200)
                        {
                            detail = "HTTP " + code;
                            return SessionState.Unknown;
                        }

                        string body = ReadHead(resp, 64 * 1024);
                        if (BodyLooksLikeLogin(body))
                        {
                            detail = "门户返回登录表单";
                            NativeMethods.Log("KeepAlive", "Portal ping => Expired (" + detail + ")");
                            return SessionState.Expired;
                        }

                        // Extend Liferay portal session explicitly if running against the enterprise portal
                        if (pu.Host.IndexOf("portal.", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try
                            {
                                string extUrl = pu.GetLeftPart(UriPartial.Authority) + "/c/portal/extend_session?_t=" + DateTime.Now.Ticks;
                                HttpWebRequest extReq = (HttpWebRequest)WebRequest.Create(extUrl);
                                extReq.Method = "GET";
                                extReq.AllowAutoRedirect = false;
                                extReq.KeepAlive = false;
                                extReq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; WOW64; Trident/7.0; rv:11.0) like Gecko";
                                extReq.Timeout = 6000;
                                string extCookies = NativeMethods.GetCookies(extUrl);
                                if (string.IsNullOrEmpty(extCookies)) extCookies = firstCookies;
                                if (!string.IsNullOrEmpty(extCookies)) extReq.Headers.Add("Cookie", extCookies);
                                using (HttpWebResponse extResp = (HttpWebResponse)extReq.GetResponse()) { }
                            }
                            catch { }
                        }

                        detail = string.Format("HTTP 200 (hops={0})", hop);
                        NativeMethods.Log("KeepAlive", string.Format("Portal ping => Alive ({0})", detail));
                        return SessionState.Alive;
                    }
                }
                detail = "门户重定向过多";
                return SessionState.Unknown;
            }
            catch (Exception ex)
            {
                detail = "门户异常: " + ex.Message;
                return SessionState.Unknown;
            }
        }

        /// <summary>
        /// Touches the IAM /idp/ servlet session with existing WinINet cookies (without following redirects
        /// or generating OAuth codes) so IAM SSO stays warm across 4h / 8h / full-day workdays.
        /// </summary>
        private static void TouchIamSession()
        {
            try
            {
                string curIam;
                lock (sync) { curIam = iamBase ?? DefaultIamBase; }
                string authPath = curIam + "/idp/authCenter/authenticate";
                string cookies = NativeMethods.GetCookies(authPath);
                if (string.IsNullOrEmpty(cookies))
                {
                    cookies = NativeMethods.GetCookies(curIam + "/idp/");
                }
                if (string.IsNullOrEmpty(cookies))
                {
                    cookies = NativeMethods.GetCookies(curIam + "/");
                }
                if (string.IsNullOrEmpty(cookies)) return;

                PrepareTls();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(curIam + "/idp/?_ka=" + DateTime.Now.Ticks);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.KeepAlive = false;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; WOW64; Trident/7.0; rv:11.0) like Gecko";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.Headers.Add("Cookie", cookies);
                try
                {
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                }
                catch (WebException wex)
                {
                    using (wex.Response) { }
                }
            }
            catch
            {
            }
        }

        private static string ReadHead(HttpWebResponse resp, int max)
        {
            try
            {
                Encoding enc = Encoding.UTF8;
                try { if (!string.IsNullOrEmpty(resp.CharacterSet)) enc = Encoding.GetEncoding(resp.CharacterSet); } catch { }
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[max];
                    int total = 0, n;
                    while (total < max && (n = s.Read(buf, total, max - total)) > 0) total += n;
                    return enc.GetString(buf, 0, total);
                }
            }
            catch
            {
                return "";
            }
        }

        private static string Trim(string s)
        {
            if (s == null) return "";
            return s.Length > 160 ? s.Substring(0, 160) + "..." : s;
        }

        #region Shared Credential Auto-Fill Helper

        private static string EscapeJsString(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\")
                    .Replace("'", "\\'")
                    .Replace("\"", "\\\"")
                    .Replace("\r", "\\r")
                    .Replace("\n", "\\n")
                    .Replace("\t", "\\t")
                    .Replace("\u2028", "\\u2028")
                    .Replace("\u2029", "\\u2029");
        }

        /// <summary>
        /// Safely injects saved DPAPI credentials into verified enterprise HTTPS login pages (React/Vue/JSP compatible),
        /// with automatic SPA retry and optional gated auto-submit.
        /// </summary>
        public static void TryAutoFillBrowser(
            ExtendedWebBrowser targetBrowser,
            AppConfig cfg,
            bool allowOverwrite,
            bool autoSubmit,
            Func<string, bool> canConsumeSubmit,
            Action<string> onSubmitted,
            int retryAttempt = 0)
        {
            try
            {
                if (cfg == null || !cfg.AutoFillLogin) return;
                if (string.IsNullOrEmpty(cfg.SavedUsername) || string.IsNullOrEmpty(cfg.SavedPasswordCipher)) return;
                if (targetBrowser == null || targetBrowser.IsDisposed || targetBrowser.Document == null || targetBrowser.Url == null) return;
                if (!IsTrustedCredentialUri(targetBrowser.Url)) return;

                string plainPassword = CredentialManager.DecryptPassword(cfg.SavedPasswordCipher);
                if (string.IsNullOrEmpty(plainPassword)) return;

                string safeUser = EscapeJsString(cfg.SavedUsername);
                string safePwd = EscapeJsString(plainPassword);
                string overwriteJs = allowOverwrite ? "true" : "false";

                string script = "(function(){" +
                    "try{" +
                    "  var user = '" + safeUser + "';" +
                    "  var pwd = '" + safePwd + "';" +
                    "  var allowOw = " + overwriteJs + ";" +
                    "  var protoDesc = (window.HTMLInputElement && Object.getOwnPropertyDescriptor) ? Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value') : null;" +
                    "  function setInputVal(el, val){" +
                    "    if(protoDesc && protoDesc.set){ try{ protoDesc.set.call(el, val); }catch(e){ el.value = val; } } else { el.value = val; }" +
                    "    try{ var e1 = document.createEvent('HTMLEvents'); e1.initEvent('input', true, true); el.dispatchEvent(e1); }catch(e){}" +
                    "    try{ var e2 = document.createEvent('HTMLEvents'); e2.initEvent('change', true, true); el.dispatchEvent(e2); }catch(e){}" +
                    "  }" +
                    "  var pwdInputs = document.querySelectorAll('input[type=\"password\"]');" +
                    "  if(pwdInputs.length > 0){" +
                    "    var pwdInp = pwdInputs[0];" +
                    "    for(var p=0; p<pwdInputs.length; p++){ if(pwdInputs[p].offsetParent !== null){ pwdInp = pwdInputs[p]; break; } }" +
                    "    if(!allowOw && pwdInp.value && pwdInp.value.length > 0){ return 'already_filled'; }" +
                    "    var form = pwdInp.form || document;" +
                    "    var txtInputs = form.querySelectorAll('input[type=\"text\"], input:not([type])');" +
                    "    for(var i=0; i<txtInputs.length; i++){" +
                    "      var inp = txtInputs[i];" +
                    "      if(!inp.readOnly && !inp.disabled && (inp.offsetParent !== null || txtInputs.length === 1)){" +
                    "        setInputVal(inp, user);" +
                    "        break;" +
                    "      }" +
                    "    }" +
                    "    setInputVal(pwdInp, pwd);" +
                    "    return 'filled';" +
                    "  }" +
                    "}catch(e){}" +
                    "return '';" +
                    "})();";

                string filled = targetBrowser.Document.InvokeScript("eval", new object[] { script }) as string;
                string pageUrl = targetBrowser.Url.AbsoluteUri;

                if (filled != "filled" && filled != "already_filled")
                {
                    if (retryAttempt < 5 &&
                        (pageUrl.IndexOf("iam.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         pageUrl.IndexOf("/ac/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         pageUrl.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        string expectedUrl = pageUrl;
                        System.Windows.Forms.Timer spaTimer = new System.Windows.Forms.Timer();
                        spaTimer.Interval = 700;
                        spaTimer.Tick += delegate
                        {
                            spaTimer.Stop();
                            spaTimer.Dispose();
                            try
                            {
                                if (!targetBrowser.IsDisposed && targetBrowser.Url != null &&
                                    string.Equals(targetBrowser.Url.AbsoluteUri, expectedUrl, StringComparison.OrdinalIgnoreCase))
                                {
                                    TryAutoFillBrowser(targetBrowser, cfg, allowOverwrite, autoSubmit, canConsumeSubmit, onSubmitted, retryAttempt + 1);
                                }
                            }
                            catch { }
                        };
                        spaTimer.Start();
                    }
                    return;
                }

                if (autoSubmit && canConsumeSubmit != null && canConsumeSubmit(pageUrl))
                {
                    string submitScript = "(function(){" +
                        "try{" +
                        "  var p = document.querySelector('input[type=\"password\"]');" +
                        "  if(!p) return '';" +
                        "  var f = p.form;" +
                        "  var root = f || document;" +
                        "  var btn = root.querySelector('input[type=\"submit\"], button[type=\"submit\"], input[type=\"image\"]');" +
                        "  if(!btn){" +
                        "    var cands = root.querySelectorAll('button, input[type=\"button\"], a, div[role=\"button\"]');" +
                        "    for(var i=0;i<cands.length;i++){" +
                        "      var t = (cands[i].innerText || cands[i].value || '');" +
                        "      if(/登录|登\\s*录|Login|Log In|Sign In/i.test(t)){ btn = cands[i]; break; }" +
                        "    }" +
                        "  }" +
                        "  if(btn){ btn.click(); return 'clicked'; }" +
                        "  if(f){ f.submit(); return 'submitted'; }" +
                        "}catch(e){}" +
                        "return '';" +
                        "})();";
                    string submitResult = targetBrowser.Document.InvokeScript("eval", new object[] { submitScript }) as string;
                    if ((submitResult == "clicked" || submitResult == "submitted") && onSubmitted != null)
                    {
                        onSubmitted(pageUrl + " => " + submitResult);
                    }
                }
            }
            catch
            {
            }
        }

        #endregion

        #region Hidden keep-alive & silent SSO browser

        private static bool IsInteractiveLoginUiUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string low = url.ToLowerInvariant();
            return low.Contains("appslogin") || low.Contains("appslocallogin") ||
                   low.Contains("sessionexpired") || low.Contains("/ac/");
        }

        private static bool CanUseHiddenCredentials(AppConfig cfg, Uri targetUri)
        {
            if (cfg == null || !cfg.AutoRescue || !cfg.AutoFillLogin) return false;
            if (string.IsNullOrEmpty(cfg.SavedUsername) || string.IsNullOrEmpty(cfg.SavedPasswordCipher)) return false;
            if (targetUri != null && !IsTrustedCredentialUri(targetUri)) return false;
            lock (sync)
            {
                return hiddenCredentialSubmitsThisEpisode < 1;
            }
        }

        private static void EndSilentRecovery(bool succeeded, string logReason)
        {
            bool wasActive;
            SessionState curState;
            lock (sync)
            {
                wasActive = hiddenAllowSsoFlow;
                hiddenAllowSsoFlow = false;
                curState = state;
            }
            if (ssoWatchdogTimer != null)
            {
                ssoWatchdogTimer.Stop();
            }
            if (wasActive && !string.IsNullOrEmpty(logReason))
            {
                NativeMethods.Log("KeepAlive", logReason);
            }
            if (!succeeded && wasActive)
            {
                try { if (hiddenBrowser != null && !hiddenBrowser.IsDisposed && hiddenBrowser.IsBusy) hiddenBrowser.Stop(); } catch { }
                RaiseStateChecked(curState, curState);
            }
        }

        private static void EnsureHiddenBrowser(Control uiOwner)
        {
            if (hiddenBrowser != null && !hiddenBrowser.IsDisposed) return;

            hiddenBrowser = new ExtendedWebBrowser();
            hiddenBrowser.SuppressDialogs = true;
            hiddenBrowser.IsHiddenKeepAlive = true;
            hiddenBrowser.Size = new System.Drawing.Size(1, 1);
            hiddenBrowser.Location = new System.Drawing.Point(-100, -100);
            hiddenBrowser.TabStop = false;
            hiddenBrowser.NewWindow += delegate (object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; };
            hiddenBrowser.NewWindow2Event += delegate (object s, NewWindow2EventArgs e) { e.Cancel = true; };
            hiddenBrowser.NewWindow3Event += delegate (object s, NewWindow3EventArgs e) { e.Cancel = true; };

            if (ssoWatchdogTimer == null)
            {
                ssoWatchdogTimer = new System.Windows.Forms.Timer();
                ssoWatchdogTimer.Interval = SilentRecoveryTimeoutSeconds * 1000;
                ssoWatchdogTimer.Tick += delegate
                {
                    ssoWatchdogTimer.Stop();
                    if (IsSilentRecoveryInProgress || hiddenAllowSsoFlow)
                    {
                        EndSilentRecovery(false, "Silent SSO recovery timed out after " + SilentRecoveryTimeoutSeconds + "s.");
                    }
                };
            }

            hiddenBrowser.Navigating += delegate (object s, WebBrowserNavigatingEventArgs e)
            {
                try
                {
                    if (e.Url == null || hiddenHost == null) return;
                    if (e.Url.Scheme != "http" && e.Url.Scheme != "https") return;
                    string target = e.Url.ToString();

                    if (target.IndexOf("logout", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        e.Cancel = true;
                        EndSilentRecovery(false, "Hidden browser blocked logout URL: " + Trim(target));
                        return;
                    }

                    bool allowSso;
                    lock (sync) { allowSso = hiddenAllowSsoFlow; }

                    if (allowSso)
                    {
                        bool sameEbsHost = string.Equals(e.Url.Host, hiddenHost, StringComparison.OrdinalIgnoreCase);
                        bool trustedEnterprise = IsTrustedEnterpriseHost(e.Url.Host);
                        if (!sameEbsHost && !trustedEnterprise)
                        {
                            e.Cancel = true;
                            EndSilentRecovery(false, "Silent SSO blocked untrusted redirect: " + Trim(target));
                            return;
                        }

                        if (IsInteractiveLoginUiUrl(target))
                        {
                            AppConfig cfg = GetCurrentConfig();
                            if (!CanUseHiddenCredentials(cfg, e.Url))
                            {
                                e.Cancel = true;
                                EndSilentRecovery(false, "Silent SSO aborted (interactive login required): " + Trim(target));
                                return;
                            }
                            NativeMethods.Log("KeepAlive", "Silent SSO reached login UI; attempting 1-shot background credential re-auth: " + Trim(target));
                        }
                        return;
                    }

                    if (!string.Equals(e.Url.Host, hiddenHost, StringComparison.OrdinalIgnoreCase))
                    {
                        e.Cancel = true;
                        NativeMethods.Log("KeepAlive", "Hidden browser blocked off-EBS redirect: " + Trim(target));
                        return;
                    }

                    if (LooksLikeLogin(target))
                    {
                        e.Cancel = true;
                        NativeMethods.Log("KeepAlive", "Hidden browser blocked same-host login redirect: " + Trim(target));
                    }
                }
                catch { }
            };

            hiddenBrowser.DocumentCompleted += delegate (object s, WebBrowserDocumentCompletedEventArgs e)
            {
                try
                {
                    if (hiddenBrowser == null || hiddenBrowser.IsDisposed) return;

                    // Ignore subframe completions (e.g. t.htm, blank.html, about:blank) so only top-document state drives decisions
                    if (e.Url != null && hiddenBrowser.Url != null &&
                        !string.Equals(e.Url.AbsoluteUri, hiddenBrowser.Url.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    string u = (hiddenBrowser.Url != null ? hiddenBrowser.Url.ToString() : (e.Url != null ? e.Url.ToString() : ""));
                    if (string.IsNullOrEmpty(u) || string.Equals(u, "about:blank", StringComparison.OrdinalIgnoreCase)) return;

                    bool login = false;
                    try
                    {
                        if (hiddenBrowser.Document != null)
                        {
                            foreach (HtmlElement inp in hiddenBrowser.Document.GetElementsByTagName("input"))
                            {
                                if (string.Equals(inp.GetAttribute("type"), "password", StringComparison.OrdinalIgnoreCase)) { login = true; break; }
                            }
                        }
                    }
                    catch { }

                    bool allowSso;
                    lock (sync) { allowSso = hiddenAllowSsoFlow; }

                    if (allowSso)
                    {
                        NativeMethods.Log("KeepAlive", string.Format("Silent SSO page loaded: {0} loginForm={1}", Trim(u), login));
                        if (!login && u.IndexOf("/OA_HTML/OA.jsp", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            u.IndexOf("Login", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            EndSilentRecovery(true, "Silent SSO succeeded! Re-verifying EBS session.");
                            CheckNowAsync("sso-refreshed");
                            return;
                        }

                        if (login || IsInteractiveLoginUiUrl(u))
                        {
                            AppConfig cfg = GetCurrentConfig();
                            Uri curUri = hiddenBrowser.Url;
                            if (CanUseHiddenCredentials(cfg, curUri))
                            {
                                TryAutoFillBrowser(
                                    hiddenBrowser,
                                    cfg,
                                    true,
                                    true,
                                    delegate
                                    {
                                        lock (sync)
                                        {
                                            if (hiddenCredentialSubmitsThisEpisode >= 1) return false;
                                            hiddenCredentialSubmitsThisEpisode++;
                                            return true;
                                        }
                                    },
                                    delegate (string info)
                                    {
                                        NativeMethods.Log("KeepAlive", "Silent background login auto-submitted (1/1): " + Trim(info));
                                    });
                            }
                            else
                            {
                                EndSilentRecovery(false, "Silent SSO ended on login form (auto-login budget exhausted or disabled).");
                            }
                        }
                        return;
                    }

                    if (login)
                    {
                        NativeMethods.Log("KeepAlive", "Hidden browser detected unexpected login form: " + Trim(u));
                        CheckNowAsync("hidden-browser-login");
                    }
                }
                catch { }
            };
            uiOwner.Controls.Add(hiddenBrowser);
            hiddenBrowser.SendToBack();
        }

        /// <summary>
        /// Loads the EBS home page in an invisible WebBrowser that shares the WinINet cookie jar with the
        /// Forms applet. Only runs after PingEbs confirms Alive; any login or off-EBS redirect is cancelled.
        /// </summary>
        private static void RefreshHiddenBrowser(Control uiOwner)
        {
            try
            {
                string curEbs;
                bool allowSso;
                lock (sync)
                {
                    curEbs = ebsBase;
                    allowSso = hiddenAllowSsoFlow;
                }
                if (curEbs == null || allowSso) return;
                if (State != SessionState.Alive) return;     // never touch the jar unless confirmed Alive

                EnsureHiddenBrowser(uiOwner);
                Uri target = new Uri(curEbs + HomePath + "&_kh=" + DateTime.Now.Ticks);
                hiddenHost = target.Host;
                hiddenBrowser.Navigate(target);
            }
            catch (Exception ex)
            {
                NativeMethods.Log("KeepAlive_Error", "Hidden browser: " + ex.Message);
            }
        }

        /// <summary>
        /// Executes the reserved silent /OA_HTML/ssologin refresh on the UI thread.
        /// </summary>
        private static void StartSilentSsoOnUiThread(Control uiOwner)
        {
            try
            {
                string curEbs;
                int attemptNum;
                lock (sync)
                {
                    curEbs = ebsBase;
                    attemptNum = ssoRefreshAttemptsThisEpisode;
                }
                if (curEbs == null || State != SessionState.Expired)
                {
                    EndSilentRecovery(false, null);
                    return;
                }

                EnsureHiddenBrowser(uiOwner);
                Uri target = new Uri(curEbs + "/OA_HTML/ssologin");
                hiddenHost = target.Host;
                if (ssoWatchdogTimer != null)
                {
                    ssoWatchdogTimer.Stop();
                    ssoWatchdogTimer.Start();
                }
                NativeMethods.Log("KeepAlive", string.Format("Attempting silent SSO refresh ({0}/2): {1}", attemptNum, target));
                hiddenBrowser.Navigate(target);
            }
            catch (Exception ex)
            {
                EndSilentRecovery(false, "Silent SSO refresh error: " + ex.Message);
            }
        }

        public static void DisposeHiddenBrowser()
        {
            try
            {
                lock (sync) { hiddenAllowSsoFlow = false; }
                if (ssoWatchdogTimer != null)
                {
                    ssoWatchdogTimer.Stop();
                    ssoWatchdogTimer.Dispose();
                    ssoWatchdogTimer = null;
                }
                if (hiddenBrowser != null)
                {
                    hiddenBrowser.Dispose();
                    hiddenBrowser = null;
                }
            }
            catch
            {
            }
        }

        #endregion
    }
}
