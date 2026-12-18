using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace PcMonitor
{
    class Program
    {
        // ==================== Win32 System APIs ====================
        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MEMORYSTATUSEX()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        // ==================== Win32 Display & Kiosk Window Placement APIs ====================
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICEW
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        // ==================== Core Audio COM (Loopback + Master Volume) ====================
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            int RegisterEndpointNotificationCallback(IntPtr pClient);
            int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out int pdwState);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            int GetBufferSize(out uint pNumBufferFrames);
            int GetStreamLatency(out long phnsLatency);
            int GetCurrentPadding(out uint pNumPaddingFrames);
            int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            int GetMixFormat(out IntPtr ppDeviceFormat);
            int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            int Start();
            int Stop();
            int Reset();
            int SetEventHandle(IntPtr eventHandle);
            int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out int pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            int ReleaseBuffer(uint numFramesRead);
            int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        // ==================== Shared State ====================
        static readonly object _lock = new object();
        static readonly object _mediaLock = new object();
        static readonly object _audioLock = new object();
        static readonly object _volLock = new object();
        static readonly object _lyricsLock = new object();
        static readonly object _authLock = new object();

        const int MAX_SSE_CLIENTS = 6;
        static int _activeSseClients = 0;
        static bool _showHostname = false;
        static bool _showDiskLabels = false;
        static bool _hideProcesses = false;
        static string _accessPin = "";
        static readonly HashSet<string> _validSessions = new HashSet<string>();
        static readonly object _usbLock = new object();
        static HashSet<string> _usbIps = new HashSet<string>();
        static int _serverPort = 8080;
        static bool _autoOpenUsbScreen = true;
        static bool _enableAndroidAdbUsb = false;
        const string KIOSK_TITLE = "iPad PC Monitor";

        static string _latestJson = "{\"ready\":false}";
        static string _latestAudioJson = "{\"active\":false,\"level\":0,\"bass\":0,\"mid\":0,\"high\":0,\"beat\":false,\"bands\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0]}";
        static MediaState _mediaState = new MediaState();
        static byte[] _thumbBytes = null;
        static string _thumbContentType = "image/jpeg";
        static string _lyricsJson = "{\"found\":false}";
        static string _lyricsTrackSig = "";
        static GlobalSystemMediaTransportControlsSessionManager _smtcMgr = null;

        static string _webRoot = "";
        static string _cpuName = "CPU";
        static volatile bool _running = true;

        static ulong _prevIdle = 0;
        static ulong _prevKernel = 0;
        static ulong _prevUser = 0;
        static bool _hasPrevCpu = false;

        static long _prevNetRx = 0;
        static long _prevNetTx = 0;
        static DateTime _prevNetTime = DateTime.MinValue;

        static void StopPreviousInstances()
        {
            try
            {
                int currentPid = Process.GetCurrentProcess().Id;
                Process[] existing = Process.GetProcessesByName("MonitorServer");
                bool closedAny = false;
                for (int i = 0; i < existing.Length; i++)
                {
                    Process p = existing[i];
                    try
                    {
                        if (p.Id != currentPid)
                        {
                            p.Kill();
                            p.WaitForExit(1500);
                            closedAny = true;
                        }
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
                if (closedAny)
                {
                    Console.WriteLine("  [INFO] Se cerro automaticamente una instancia previa de MonitorServer.");
                    Thread.Sleep(250);
                }
            }
            catch { }
        }

        static TcpListener BindListenerWithFallback(int requestedPort, out int actualPort)
        {
            for (int offset = 0; offset <= 10; offset++)
            {
                int candidate = requestedPort + offset;
                if (candidate > 65535) break;
                TcpListener candidateListener = new TcpListener(IPAddress.Any, candidate);
                try
                {
                    candidateListener.Start();
                    actualPort = candidate;
                    if (offset > 0)
                    {
                        Console.WriteLine("  [AVISO] El puerto " + requestedPort + " estaba ocupado por otro programa. Usando puerto " + actualPort + ".");
                    }
                    return candidateListener;
                }
                catch (SocketException)
                {
                    try { candidateListener.Stop(); } catch { }
                }
            }
            actualPort = requestedPort;
            return null;
        }

        static void Main(string[] args)
        {
            try
            {
                RunServer(args);
            }
            catch (Exception ex)
            {
                Console.WriteLine("");
                Console.WriteLine("  [ERROR] No se pudo iniciar MonitorServer: " + ex.Message);
                Console.WriteLine("  Presiona Enter para salir...");
                try { Console.ReadLine(); } catch { }
                Environment.Exit(1);
            }
        }

        static void RunServer(string[] args)
        {
            ThreadPool.SetMinThreads(32, 32);
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;

            int port = 8080;
            string envPin = Environment.GetEnvironmentVariable("MONITOR_PIN");
            if (!string.IsNullOrEmpty(envPin)) _accessPin = envPin.Trim();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                int parsedPort;
                if (int.TryParse(a, out parsedPort) && parsedPort > 0 && parsedPort < 65536)
                {
                    port = parsedPort;
                }
                else if (string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out parsedPort) && parsedPort > 0 && parsedPort < 65536) port = parsedPort;
                }
                else if (string.Equals(a, "--pin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    _accessPin = (args[++i] ?? "").Trim();
                }
                else if (string.Equals(a, "--show-hostname", StringComparison.OrdinalIgnoreCase))
                {
                    _showHostname = true;
                }
                else if (string.Equals(a, "--show-labels", StringComparison.OrdinalIgnoreCase))
                {
                    _showDiskLabels = true;
                }
                else if (string.Equals(a, "--no-processes", StringComparison.OrdinalIgnoreCase))
                {
                    _hideProcesses = true;
                }
                else if (string.Equals(a, "--no-auto-usb", StringComparison.OrdinalIgnoreCase))
                {
                    _autoOpenUsbScreen = false;
                }
                else if (string.Equals(a, "--android-usb", StringComparison.OrdinalIgnoreCase))
                {
                    _enableAndroidAdbUsb = true;
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _webRoot = Path.Combine(baseDir, "web");
            if (!Directory.Exists(_webRoot))
            {
                _webRoot = Path.Combine(Directory.GetCurrentDirectory(), "web");
            }

            StopPreviousInstances();

            int boundPort;
            TcpListener listener = BindListenerWithFallback(port, out boundPort);
            if (listener == null)
            {
                Console.WriteLine("  [ERROR] Los puertos " + port + " al " + (port + 10) + " estan ocupados.");
                Console.WriteLine("  Ejecuta: MonitorServer.exe --port 9090");
                Console.WriteLine("  Presiona Enter para salir...");
                try { Console.ReadLine(); } catch { }
                return;
            }
            port = boundPort;
            _serverPort = port;

            _cpuName = ReadCpuName();
            PrimeCounters();

            StartBgThread(SamplerLoop, ThreadPriority.Normal);
            StartBgThread(MediaMonitorLoop, ThreadPriority.Normal);
            StartBgThread(AudioCaptureLoop, ThreadPriority.AboveNormal);
            StartBgThread(UsbWatcherLoop, ThreadPriority.BelowNormal);
            if (_autoOpenUsbScreen)
            {
                StartBgThread(SpacedeskWatcherLoop, ThreadPriority.BelowNormal);
            }
            if (_enableAndroidAdbUsb)
            {
                StartBgThread(AndroidAdbWatcherLoop, ThreadPriority.BelowNormal);
            }
            StartBgThread(ConsoleShortcutLoop, ThreadPriority.BelowNormal);

            Console.WriteLine("==================================================");
            Console.WriteLine("  PC + YouTube Music Monitor (iPad & Android)");
            Console.WriteLine("==================================================");
            Console.WriteLine("  Puerto: " + port);
            Console.WriteLine("  Red permitida: Solo USB / Cable / Red privada (RFC 1918 / Loopback)");
            Console.WriteLine("  Proteccion PIN: " + (string.IsNullOrEmpty(_accessPin) ? "Desactivada (opcional con --pin o MONITOR_PIN)" : "ACTIVA"));
            Console.WriteLine("  Privacidad host: " + (_showHostname ? "Mostrando nombre real" : "Oculto ('Mi PC')"));
            Console.WriteLine("");
            Console.WriteLine("  ATAJOS RAPIDOS EN CONSOLA:");
            Console.WriteLine("  - Tecla [I]: Enviar ventana a pantalla Spacedesk (iPad).");
            Console.WriteLine("  - Tecla [A]: Conectar Android por cable USB via ADB (60 FPS en 127.0.0.1).");
            Console.WriteLine("");
            Console.WriteLine("  Direcciones activas (Safari iPad / Chrome o Brave en Android):");
            Console.WriteLine("  [USB ADB / Spacedesk / Local] -> http://127.0.0.1:" + port + "/");
            List<EndpointEntry> eps = GetLocalEndpoints(true);
            for (int i = 0; i < eps.Count; i++)
            {
                Console.WriteLine("  [" + eps[i].Kind + "] -> http://" + eps[i].Ip + ":" + port + "/  (" + eps[i].AdapterName + ")");
            }
            Console.WriteLine("");
            Console.WriteLine("  Presiona Ctrl+C para detener.");
            Console.WriteLine("==================================================");

            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
            {
                _running = false;
                try { listener.Stop(); } catch { }
            };

            while (_running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    client.NoDelay = true;
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                }
            }
        }

        static void StartBgThread(ThreadStart entry, ThreadPriority prio)
        {
            Thread t = new Thread(entry);
            t.IsBackground = true;
            t.Priority = prio;
            t.Start();
        }

        // ==================== HTTP Security & Server ====================
        static bool IsPrivateOrLoopbackClient(TcpClient client)
        {
            try
            {
                IPEndPoint ep = client.Client.RemoteEndPoint as IPEndPoint;
                if (ep == null || ep.Address == null) return false;
                IPAddress ip = ep.Address;
                if (IPAddress.IsLoopback(ip)) return true;
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    byte[] b = ip.GetAddressBytes();
                    if (b.Length == 4)
                    {
                        if (b[0] == 127) return true;
                        if (b[0] == 10) return true;
                        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                        if (b[0] == 192 && b[1] == 168) return true;
                        if (b[0] == 169 && b[1] == 254) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a);
            byte[] bb = Encoding.UTF8.GetBytes(b);
            int diff = ba.Length ^ bb.Length;
            int max = Math.Max(ba.Length, bb.Length);
            for (int i = 0; i < max; i++)
            {
                byte xa = i < ba.Length ? ba[i] : (byte)0;
                byte xb = i < bb.Length ? bb[i] : (byte)0;
                diff |= (xa ^ xb);
            }
            return diff == 0;
        }

        static string GenerateSessionToken()
        {
            byte[] raw = new byte[32];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(raw);
            }
            StringBuilder sb = new StringBuilder(64);
            for (int i = 0; i < raw.Length; i++) sb.Append(raw[i].ToString("x2"));
            return sb.ToString();
        }

        static bool IsAuthorized(Dictionary<string, string> headers)
        {
            if (string.IsNullOrEmpty(_accessPin)) return true;

            string pinHdr;
            if (headers.TryGetValue("X-Monitor-Pin", out pinHdr) && ConstantTimeEquals(pinHdr.Trim(), _accessPin))
            {
                return true;
            }

            string cookieHdr;
            if (headers.TryGetValue("Cookie", out cookieHdr) && !string.IsNullOrEmpty(cookieHdr))
            {
                string[] parts = cookieHdr.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string kv = parts[i].Trim();
                    if (kv.StartsWith("mon_sid=", StringComparison.Ordinal))
                    {
                        string tok = kv.Substring(8).Trim();
                        lock (_authLock)
                        {
                            if (_validSessions.Contains(tok)) return true;
                        }
                    }
                }
            }
            return false;
        }

        static bool IsValidCsrfPost(string method, Dictionary<string, string> headers)
        {
            if (method != "POST") return false;

            string clientHdr;
            if (!headers.TryGetValue("X-Monitor-Client", out clientHdr) || clientHdr.Trim() != "1")
                return false;

            string secSite;
            if (headers.TryGetValue("Sec-Fetch-Site", out secSite))
            {
                string sf = secSite.Trim().ToLowerInvariant();
                if (sf != "same-origin" && sf != "none") return false;
            }

            string originHdr;
            string hostHdr;
            if (headers.TryGetValue("Origin", out originHdr) && !string.IsNullOrEmpty(originHdr) &&
                headers.TryGetValue("Host", out hostHdr) && !string.IsNullOrEmpty(hostHdr))
            {
                try
                {
                    Uri u = new Uri(originHdr.Trim());
                    string originHost = u.IsDefaultPort ? u.Host : (u.Host + ":" + u.Port);
                    if (!string.Equals(originHost, hostHdr.Trim(), StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                catch
                {
                    return false;
                }
            }
            return true;
        }

        static void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                if (!IsPrivateOrLoopbackClient(client))
                {
                    try { client.Close(); } catch { }
                    return;
                }

                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    byte[] buffer = new byte[4096];
                    int bytesRead = stream.Read(buffer, 0, buffer.Length);
                    if (bytesRead <= 0) return;

                    string requestText = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                    string[] lines = requestText.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string[] parts = lines[0].Split(' ');
                    if (parts.Length < 2) return;

                    string method = parts[0].ToUpperInvariant();
                    string rawPath = parts[1];
                    int qIdx = rawPath.IndexOf('?');
                    string path = qIdx >= 0 ? rawPath.Substring(0, qIdx) : rawPath;
                    string query = qIdx >= 0 ? rawPath.Substring(qIdx + 1) : "";

                    Dictionary<string, string> reqHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int h = 1; h < lines.Length; h++)
                    {
                        if (string.IsNullOrEmpty(lines[h])) break;
                        int col = lines[h].IndexOf(':');
                        if (col > 0)
                        {
                            string hk = lines[h].Substring(0, col).Trim();
                            string hv = lines[h].Substring(col + 1).Trim();
                            reqHeaders[hk] = hv;
                        }
                    }

                    if (method != "GET" && method != "HEAD" && method != "POST")
                    {
                        SendResponse(stream, "405 Method Not Allowed", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Method Not Allowed"), false, false, null);
                        return;
                    }

                    if (path == "/api/health")
                    {
                        string hJson = "{\"ok\":true,\"pinRequired\":" + (string.IsNullOrEmpty(_accessPin) ? "false" : "true") + "}";
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(hJson), method == "HEAD", false, null);
                        return;
                    }

                    if (path == "/api/auth")
                    {
                        if (!IsValidCsrfPost(method, reqHeaders))
                        {
                            SendResponse(stream, "403 Forbidden", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"csrf_blocked\"}"), false, false, null);
                            return;
                        }
                        if (string.IsNullOrEmpty(_accessPin))
                        {
                            SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false, false, null);
                            return;
                        }
                        string candidatePin;
                        reqHeaders.TryGetValue("X-Monitor-Pin", out candidatePin);
                        if (!ConstantTimeEquals((candidatePin ?? "").Trim(), _accessPin))
                        {
                            Thread.Sleep(450);
                            SendResponse(stream, "401 Unauthorized", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"invalid_pin\"}"), false, false, null);
                            return;
                        }
                        string sid = GenerateSessionToken();
                        lock (_authLock)
                        {
                            if (_validSessions.Count >= 32) _validSessions.Clear();
                            _validSessions.Add(sid);
                        }
                        string setCookie = "Set-Cookie: mon_sid=" + sid + "; Path=/; HttpOnly; SameSite=Strict\r\n";
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false, false, setCookie);
                        return;
                    }

                    if (path == "/" || path == "/index.html")
                    {
                        string indexPath = Path.Combine(_webRoot, "index.html");
                        if (File.Exists(indexPath))
                        {
                            byte[] htmlBytes = File.ReadAllBytes(indexPath);
                            SendResponse(stream, "200 OK", "text/html; charset=utf-8", htmlBytes, method == "HEAD", false, null);
                        }
                        else
                        {
                            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("index.html not found"), method == "HEAD", false, null);
                        }
                        return;
                    }

                    if (path == "/manifest.webmanifest")
                    {
                        string mfPath = Path.Combine(_webRoot, "manifest.webmanifest");
                        if (File.Exists(mfPath))
                        {
                            SendResponse(stream, "200 OK", "application/manifest+json; charset=utf-8", File.ReadAllBytes(mfPath), method == "HEAD", true, null);
                        }
                        else
                        {
                            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("manifest not found"), method == "HEAD", false, null);
                        }
                        return;
                    }

                    if (path == "/icon.svg" || path == "/favicon.ico")
                    {
                        string icPath = Path.Combine(_webRoot, "icon.svg");
                        if (File.Exists(icPath))
                        {
                            SendResponse(stream, "200 OK", "image/svg+xml; charset=utf-8", File.ReadAllBytes(icPath), method == "HEAD", true, null);
                        }
                        else
                        {
                            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("icon not found"), method == "HEAD", false, null);
                        }
                        return;
                    }

                    if (path == "/sw.js")
                    {
                        string swPath = Path.Combine(_webRoot, "sw.js");
                        if (File.Exists(swPath))
                        {
                            SendResponse(stream, "200 OK", "application/javascript; charset=utf-8", File.ReadAllBytes(swPath), method == "HEAD", false, "Service-Worker-Allowed: /\r\n");
                        }
                        else
                        {
                            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("sw not found"), method == "HEAD", false, null);
                        }
                        return;
                    }

                    // All /api/* data and control endpoints below require authorization if PIN is active
                    if (!IsAuthorized(reqHeaders))
                    {
                        SendResponse(stream, "401 Unauthorized", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"error\":\"pin_required\"}"), method == "HEAD", false, null);
                        return;
                    }

                    if (path == "/api/metrics")
                    {
                        string json;
                        lock (_lock) { json = _latestJson; }
                        string transportHdr = "X-Monitor-Transport: " + DetectClientTransport(client) + "\r\n";
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), method == "HEAD", false, transportHdr);
                    }
                    else if (path == "/api/audio")
                    {
                        string audioJson;
                        lock (_audioLock) { audioJson = _latestAudioJson; }
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(audioJson), method == "HEAD", false, null);
                    }
                    else if (path == "/api/audio/stream")
                    {
                        bool ecoSse = GetQueryParam(query, "eco") == "1";
                        StreamAudioSse(client, stream, ecoSse);
                        return;
                    }
                    else if (path == "/api/media/thumb")
                    {
                        byte[] img;
                        string ctype;
                        lock (_mediaLock)
                        {
                            img = _thumbBytes;
                            ctype = _thumbContentType;
                        }
                        if (img != null && img.Length > 0)
                        {
                            SendResponse(stream, "200 OK", ctype, img, method == "HEAD", true, null);
                        }
                        else
                        {
                            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("No thumbnail"), method == "HEAD", false, null);
                        }
                    }
                    else if (path == "/api/media/lyrics")
                    {
                        string lyr;
                        lock (_lyricsLock) { lyr = _lyricsJson; }
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(lyr), method == "HEAD", false, null);
                    }
                    else if (path == "/api/media/cmd")
                    {
                        if (!IsValidCsrfPost(method, reqHeaders))
                        {
                            SendResponse(stream, "403 Forbidden", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"csrf_blocked\"}"), false, false, null);
                            return;
                        }
                        string action = GetQueryParam(query, "action");
                        string secStr = GetQueryParam(query, "sec");
                        bool ok = ExecuteMediaCommand(action, secStr);
                        RefreshMediaOnce();
                        MediaState ms;
                        lock (_mediaLock) { ms = _mediaState; }
                        string resp = "{\"ok\":" + (ok ? "true" : "false") + ",\"status\":\"" + EscapeJson(ms.Status) + "\",\"posSec\":" + ms.PosSec.ToString("0.0", CultureInfo.InvariantCulture) + "}";
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(resp), false, false, null);
                    }
                    else if (path == "/api/volume")
                    {
                        if (!IsValidCsrfPost(method, reqHeaders))
                        {
                            SendResponse(stream, "403 Forbidden", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"csrf_blocked\"}"), false, false, null);
                            return;
                        }
                        string levelStr = GetQueryParam(query, "level");
                        string muteStr = GetQueryParam(query, "mute");
                        if (!string.IsNullOrEmpty(levelStr))
                        {
                            int lvl;
                            if (int.TryParse(levelStr, out lvl)) SetMasterVolume(lvl);
                        }
                        if (!string.IsNullOrEmpty(muteStr)) SetMasterMute(muteStr);
                        int curLvl;
                        bool curMuted;
                        GetMasterVolume(out curLvl, out curMuted);
                        string resp = "{\"level\":" + curLvl + ",\"muted\":" + (curMuted ? "true" : "false") + "}";
                        SendResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(resp), false, false, null);
                    }
                    else
                    {
                        SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not Found"), method == "HEAD", false, null);
                    }
                }
            }
            catch
            {
            }
        }

        static string GetQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return "";
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq > 0)
                {
                    string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq));
                    if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    {
                        return Uri.UnescapeDataString(pairs[i].Substring(eq + 1));
                    }
                }
            }
            return "";
        }

        static void SendResponse(NetworkStream stream, string status, string contentType, byte[] body, bool headOnly, bool allowCache, string extraHeader)
        {
            StringBuilder headers = new StringBuilder();
            headers.Append("HTTP/1.1 ").Append(status).Append("\r\n");
            headers.Append("Content-Type: ").Append(contentType).Append("\r\n");
            headers.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            headers.Append("X-Content-Type-Options: nosniff\r\n");
            headers.Append("X-Frame-Options: DENY\r\n");
            headers.Append("Referrer-Policy: no-referrer\r\n");
            if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                headers.Append("Content-Security-Policy: default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; frame-ancestors 'none'\r\n");
            }
            if (!string.IsNullOrEmpty(extraHeader))
            {
                headers.Append(extraHeader);
            }
            if (allowCache)
            {
                headers.Append("Cache-Control: private, max-age=30\r\n");
            }
            else
            {
                headers.Append("Cache-Control: no-store, no-cache, must-revalidate\r\n");
                headers.Append("Pragma: no-cache\r\n");
            }
            headers.Append("Connection: close\r\n");
            headers.Append("\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(headers.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (!headOnly && body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }

        static void StreamAudioSse(TcpClient client, NetworkStream stream, bool ecoMode)
        {
            int cur = Interlocked.Increment(ref _activeSseClients);
            try
            {
                if (cur > MAX_SSE_CLIENTS)
                {
                    SendResponse(stream, "429 Too Many Requests", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Too many SSE streams"), false, false, null);
                    return;
                }

                client.SendTimeout = 4000;
                string hdr =
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/event-stream; charset=utf-8\r\n" +
                    "X-Content-Type-Options: nosniff\r\n" +
                    "Cache-Control: no-cache, no-store\r\n" +
                    "Connection: keep-alive\r\n\r\n";
                byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                stream.Write(hdrBytes, 0, hdrBytes.Length);
                stream.Flush();

                string lastSent = "";
                int idleTicks = 0;
                int activeSleepMs = ecoMode ? 90 : 28;
                while (_running && client.Connected)
                {
                    string json;
                    lock (_audioLock) { json = _latestAudioJson; }
                    if (json != lastSent)
                    {
                        lastSent = json;
                        idleTicks = 0;
                        byte[] payload = Encoding.UTF8.GetBytes("data: " + json + "\n\n");
                        stream.Write(payload, 0, payload.Length);
                        stream.Flush();
                        Thread.Sleep(activeSleepMs);
                    }
                    else
                    {
                        // Audio is unchanged/silent: let the iPad network stack & CPU sleep!
                        idleTicks++;
                        if (idleTicks >= 130) // ~18s lightweight TCP keepalive comment (4 bytes)
                        {
                            idleTicks = 0;
                            byte[] ping = Encoding.ASCII.GetBytes(":\n\n");
                            stream.Write(ping, 0, ping.Length);
                            stream.Flush();
                        }
                        Thread.Sleep(140);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                Interlocked.Decrement(ref _activeSseClients);
            }
        }

        // ==================== Master Volume Control ====================
        static IAudioEndpointVolume GetVolumeInterface()
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice dev;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null)
                return null;
            Guid iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
            object obj;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null)
                return null;
            return (IAudioEndpointVolume)obj;
        }

        static void GetMasterVolume(out int levelPct, out bool muted)
        {
            levelPct = 0;
            muted = false;
            lock (_volLock)
            {
                try
                {
                    IAudioEndpointVolume vol = GetVolumeInterface();
                    if (vol == null) return;
                    float scalar;
                    bool m;
                    if (vol.GetMasterVolumeLevelScalar(out scalar) == 0)
                    {
                        levelPct = (int)Math.Round(scalar * 100.0f);
                        if (levelPct < 0) levelPct = 0;
                        if (levelPct > 100) levelPct = 100;
                    }
                    if (vol.GetMute(out m) == 0) muted = m;
                }
                catch { }
            }
        }

        static void SetMasterVolume(int levelPct)
        {
            if (levelPct < 0) levelPct = 0;
            if (levelPct > 100) levelPct = 100;
            lock (_volLock)
            {
                try
                {
                    IAudioEndpointVolume vol = GetVolumeInterface();
                    if (vol == null) return;
                    Guid ctx = Guid.Empty;
                    vol.SetMasterVolumeLevelScalar(levelPct / 100.0f, ref ctx);
                    if (levelPct > 0) vol.SetMute(false, ref ctx);
                }
                catch { }
            }
        }

        static void SetMasterMute(string mode)
        {
            lock (_volLock)
            {
                try
                {
                    IAudioEndpointVolume vol = GetVolumeInterface();
                    if (vol == null) return;
                    Guid ctx = Guid.Empty;
                    bool target;
                    if (string.Equals(mode, "toggle", StringComparison.OrdinalIgnoreCase))
                    {
                        bool cur;
                        vol.GetMute(out cur);
                        target = !cur;
                    }
                    else
                    {
                        target = (mode == "1" || string.Equals(mode, "true", StringComparison.OrdinalIgnoreCase));
                    }
                    vol.SetMute(target, ref ctx);
                }
                catch { }
            }
        }

        // ==================== Brave / YouTube Music SMTC Monitor & Control ====================
        class MediaState
        {
            public bool Available;
            public string App = "Brave";
            public string Status = "Stopped";
            public string Title = "";
            public string Artist = "";
            public string Album = "";
            public bool HasThumb;
            public string ThumbKey = "";
            public double PosSec;
            public double DurSec;
            public bool CanSeek;
        }

        static T WaitWinRT<T>(IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> asyncInfo, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                    tcs.TrySetResult(asyncInfo.GetResults());
                else if (status == AsyncStatus.Error)
                    tcs.TrySetException(asyncInfo.ErrorCode);
                else
                    tcs.TrySetCanceled();
            };
            return tcs.Task.GetAwaiter().GetResult();
        }

        static GlobalSystemMediaTransportControlsSession GetPreferredSession()
        {
            if (_smtcMgr == null)
            {
                _smtcMgr = WaitWinRT(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            }
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = _smtcMgr.GetSessions();
            for (int i = 0; i < sessions.Count; i++)
            {
                string appId = sessions[i].SourceAppUserModelId ?? "";
                if (appId.IndexOf("brave", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return sessions[i];
                }
            }
            return _smtcMgr.GetCurrentSession();
        }

        static bool ExecuteMediaCommand(string action, string secStr)
        {
            if (string.IsNullOrEmpty(action)) return false;
            try
            {
                GlobalSystemMediaTransportControlsSession session = GetPreferredSession();
                if (session == null) return false;

                string act = action.ToLowerInvariant();
                if (act == "playpause") return WaitWinRT(session.TryTogglePlayPauseAsync());
                if (act == "next") return WaitWinRT(session.TrySkipNextAsync());
                if (act == "prev" || act == "previous") return WaitWinRT(session.TrySkipPreviousAsync());
                if (act == "play") return WaitWinRT(session.TryPlayAsync());
                if (act == "pause") return WaitWinRT(session.TryPauseAsync());
                if (act == "seek" && !string.IsNullOrEmpty(secStr))
                {
                    double targetSec;
                    if (double.TryParse(secStr, NumberStyles.Any, CultureInfo.InvariantCulture, out targetSec))
                    {
                        if (targetSec < 0) targetSec = 0;
                        long ticks = (long)(targetSec * 10000000.0);
                        return WaitWinRT(session.TryChangePlaybackPositionAsync(ticks));
                    }
                }
            }
            catch
            {
                _smtcMgr = null;
            }
            return false;
        }

        static string CleanTrackMeta(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string r = s.Trim();
            int topicIdx = r.IndexOf(" - Topic", StringComparison.OrdinalIgnoreCase);
            if (topicIdx > 0) r = r.Substring(0, topicIdx).Trim();

            string[] tags = new string[] { "(Official", "[Official", "(Video", "[Video", "(Lyric", "[Lyric", "(Audio", "[Audio", "(Visualizer", "[Visualizer" };
            for (int i = 0; i < tags.Length; i++)
            {
                int idx = r.IndexOf(tags[i], StringComparison.OrdinalIgnoreCase);
                if (idx > 1) r = r.Substring(0, idx).Trim();
            }
            return r;
        }

        static void TriggerLyricsFetch(string title, string artist, string sig)
        {
            if (string.IsNullOrEmpty(title))
            {
                lock (_lyricsLock) { _lyricsJson = "{\"found\":false}"; }
                return;
            }
            lock (_lyricsLock)
            {
                if (_lyricsTrackSig == sig) return;
                _lyricsTrackSig = sig;
                _lyricsJson = "{\"found\":false,\"loading\":true}";
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string cleanTitle = CleanTrackMeta(title);
                string cleanArtist = CleanTrackMeta(artist);
                string resultJson = "{\"found\":false}";

                try
                {
                    // 1) Exact /api/get lookup
                    string urlGet = "https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(cleanTitle) +
                                    "&artist_name=" + Uri.EscapeDataString(cleanArtist);
                    string raw = HttpGetUtf8(urlGet, 4000);
                    if (!string.IsNullOrEmpty(raw) && raw.IndexOf("\"id\":", StringComparison.Ordinal) >= 0)
                    {
                        resultJson = "{\"found\":true,\"key\":\"" + EscapeJson(sig) + "\",\"item\":" + raw + "}";
                    }
                    else
                    {
                        // 2) Fallback /api/search lookup
                        string q = string.IsNullOrEmpty(cleanArtist) ? cleanTitle : (cleanTitle + " " + cleanArtist);
                        string urlSearch = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(q);
                        string arr = HttpGetUtf8(urlSearch, 4500);
                        if (!string.IsNullOrEmpty(arr))
                        {
                            string trimmed = arr.Trim();
                            if (trimmed.StartsWith("[") && trimmed.Length > 10 && trimmed.IndexOf("\"id\":", StringComparison.Ordinal) > 0)
                            {
                                resultJson = "{\"found\":true,\"key\":\"" + EscapeJson(sig) + "\",\"items\":" + trimmed + "}";
                            }
                        }
                    }
                }
                catch { }

                lock (_lyricsLock)
                {
                    if (_lyricsTrackSig == sig)
                    {
                        _lyricsJson = resultJson;
                    }
                }
            });
        }

        static string HttpGetUtf8(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "iPadPcMonitor/2.0";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return rd.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
        }

        static string _lastTrackSignature = "";
        static int _thumbVersion = 0;

        static void RefreshMediaOnce()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession chosen = GetPreferredSession();
                if (chosen != null)
                {
                    var pbInfo = chosen.GetPlaybackInfo();
                    var props = WaitWinRT(chosen.TryGetMediaPropertiesAsync());

                    MediaState ms = new MediaState();
                    ms.Available = !string.IsNullOrEmpty(props.Title) || !string.IsNullOrEmpty(props.Artist);
                    ms.App = string.IsNullOrEmpty(chosen.SourceAppUserModelId) ? "Media" : chosen.SourceAppUserModelId;
                    ms.Status = pbInfo.PlaybackStatus.ToString();
                    ms.Title = props.Title ?? "";
                    ms.Artist = props.Artist ?? "";
                    ms.Album = props.AlbumTitle ?? "";

                    try
                    {
                        var tl = chosen.GetTimelineProperties();
                        double dur = tl.EndTime.TotalSeconds;
                        double pos = tl.Position.TotalSeconds;
                        bool isPlaying = pbInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        if (isPlaying && tl.LastUpdatedTime.Year > 2000)
                        {
                            double elapsed = (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds;
                            if (elapsed > 0 && elapsed < 3600) pos += elapsed;
                        }
                        if (dur > 0 && pos > dur) pos = dur;
                        if (pos < 0) pos = 0;
                        ms.PosSec = Math.Round(pos, 1);
                        ms.DurSec = Math.Round(Math.Max(0, dur), 1);
                        ms.CanSeek = pbInfo.Controls != null && pbInfo.Controls.IsPlaybackPositionEnabled;
                    }
                    catch { }

                    string sig = ms.App + "|" + ms.Title + "|" + ms.Artist + "|" + ms.Album;
                    if (sig != _lastTrackSignature)
                    {
                        _lastTrackSignature = sig;
                        byte[] newThumb = null;
                        string newType = "image/jpeg";
                        if (props.Thumbnail != null)
                        {
                            newThumb = ReadThumbnailBytes(props.Thumbnail, out newType);
                        }
                        _thumbVersion++;
                        lock (_mediaLock)
                        {
                            _thumbBytes = newThumb;
                            _thumbContentType = newType;
                        }
                        TriggerLyricsFetch(ms.Title, ms.Artist, _thumbVersion.ToString(CultureInfo.InvariantCulture));
                    }

                    lock (_mediaLock)
                    {
                        ms.HasThumb = (_thumbBytes != null && _thumbBytes.Length > 0);
                        ms.ThumbKey = _thumbVersion.ToString(CultureInfo.InvariantCulture);
                        _mediaState = ms;
                    }
                }
                else
                {
                    MediaState fallback = ReadBraveWindowFallback();
                    lock (_mediaLock)
                    {
                        _mediaState = fallback;
                        if (!fallback.Available) _thumbBytes = null;
                    }
                }
            }
            catch
            {
                _smtcMgr = null;
            }
        }

        static void MediaMonitorLoop()
        {
            while (_running)
            {
                RefreshMediaOnce();
                Thread.Sleep(900);
            }
        }

        static byte[] ReadThumbnailBytes(IRandomAccessStreamReference thumbRef, out string contentType)
        {
            contentType = "image/jpeg";
            try
            {
                using (IRandomAccessStreamWithContentType stream = WaitWinRT(thumbRef.OpenReadAsync()))
                {
                    if (!string.IsNullOrEmpty(stream.ContentType)) contentType = stream.ContentType;
                    ulong size = stream.Size;
                    if (size == 0 || size > 4 * 1024 * 1024) return null;
                    uint len = (uint)size;
                    using (DataReader reader = new DataReader(stream.GetInputStreamAt(0)))
                    {
                        WaitWinRT(reader.LoadAsync(len));
                        byte[] bytes = new byte[len];
                        reader.ReadBytes(bytes);
                        return bytes;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        static MediaState ReadBraveWindowFallback()
        {
            MediaState ms = new MediaState();
            try
            {
                Process[] procs = Process.GetProcessesByName("brave");
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        string t = procs[i].MainWindowTitle ?? "";
                        int ytIdx = t.IndexOf("YouTube Music", StringComparison.OrdinalIgnoreCase);
                        if (ytIdx > 0)
                        {
                            string song = t.Substring(0, ytIdx).Trim(' ', '-', '|');
                            ms.Available = !string.IsNullOrEmpty(song);
                            ms.App = "Brave";
                            ms.Status = "Playing";
                            ms.Title = song;
                            ms.Artist = "YouTube Music";
                            return ms;
                        }
                    }
                    finally
                    {
                        try { procs[i].Dispose(); } catch { }
                    }
                }
            }
            catch { }
            return ms;
        }

        // ==================== WASAPI Loopback Audio Spectrum (Tuned Musical AGC) ====================
        static void AudioCaptureLoop()
        {
            const int FRAME_SIZE = 512;
            const int NUM_BANDS = 16;
            float[] ring = new float[FRAME_SIZE];
            int ringIdx = 0;
            double[] window = new double[FRAME_SIZE];
            for (int i = 0; i < FRAME_SIZE; i++)
            {
                window[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FRAME_SIZE - 1)));
            }

            // Musical frequency range 55 Hz -> 6.8 kHz so all 16 bands stay active
            double[] centerFreqs = new double[] {
                55, 80, 110, 150, 200, 270, 360, 480,
                650, 880, 1200, 1650, 2300, 3200, 4600, 6800
            };

            double[] smoothBands = new double[NUM_BANDS];
            double[] prevRawBands = new double[NUM_BANDS];
            double smoothLevel = 0;
            double bassAvg = 8.0;
            double fluxAvg = 4.0;
            double agcPeak = 0.04;
            int silentTicks = 0;
            int beatCooldown = 0;

            while (_running)
            {
                IAudioClient audioClient = null;
                try
                {
                    IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                    IMMDevice device;
                    if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }

                    string activeDeviceId = "";
                    try { device.GetId(out activeDeviceId); } catch { }

                    Guid iidAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                    object objClient;
                    if (device.Activate(ref iidAudioClient, 23, IntPtr.Zero, out objClient) != 0)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }
                    audioClient = (IAudioClient)objClient;

                    IntPtr mixFmt;
                    if (audioClient.GetMixFormat(out mixFmt) != 0 || mixFmt == IntPtr.Zero)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }

                    short channels = Marshal.ReadInt16(mixFmt, 2);
                    int sampleRate = Marshal.ReadInt32(mixFmt, 4);
                    short bitsPerSample = Marshal.ReadInt16(mixFmt, 14);
                    ushort formatTag = (ushort)Marshal.ReadInt16(mixFmt, 0);
                    bool isFloat = (formatTag == 3) || (formatTag == 0xFFFE && bitsPerSample == 32);

                    int initHr = audioClient.Initialize(0, 0x00020000, 1000000, 0, mixFmt, IntPtr.Zero);
                    Marshal.FreeCoTaskMem(mixFmt);
                    if (initHr != 0)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }

                    Guid iidCap = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                    object objCap;
                    if (audioClient.GetService(ref iidCap, out objCap) != 0)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }
                    IAudioCaptureClient capture = (IAudioCaptureClient)objCap;
                    if (audioClient.Start() != 0)
                    {
                        Thread.Sleep(1500);
                        continue;
                    }

                    double[] goertzelCoeff = new double[NUM_BANDS];
                    for (int b = 0; b < NUM_BANDS; b++)
                    {
                        double k = (FRAME_SIZE * centerFreqs[b]) / Math.Max(8000, sampleRate);
                        double w = (2.0 * Math.PI * k) / FRAME_SIZE;
                        goertzelCoeff[b] = 2.0 * Math.Cos(w);
                    }

                    int deviceCheckCounter = 0;

                    while (_running)
                    {
                        bool gotSamples = false;
                        double sumSq = 0;
                        int sampleCount = 0;

                        uint packetLength;
                        while (capture.GetNextPacketSize(out packetLength) == 0 && packetLength > 0)
                        {
                            IntPtr dataPtr;
                            uint framesAvail;
                            int flags;
                            ulong devPos, qpcPos;
                            int hr = capture.GetBuffer(out dataPtr, out framesAvail, out flags, out devPos, out qpcPos);
                            if (hr != 0) break;

                            bool isSilentFlag = (flags & 2) != 0;
                            if (!isSilentFlag && dataPtr != IntPtr.Zero && framesAvail > 0 && channels > 0)
                            {
                                gotSamples = true;
                                int bytesPerSample = bitsPerSample / 8;
                                int stepBytes = bytesPerSample * channels;
                                for (uint f = 0; f < framesAvail; f++)
                                {
                                    float mono = 0f;
                                    IntPtr framePtr = IntPtr.Add(dataPtr, (int)(f * stepBytes));
                                    if (isFloat && bytesPerSample == 4)
                                    {
                                        float left = (float)Marshal.PtrToStructure(framePtr, typeof(float));
                                        float right = channels > 1
                                            ? (float)Marshal.PtrToStructure(IntPtr.Add(framePtr, 4), typeof(float))
                                            : left;
                                        mono = 0.5f * (left + right);
                                    }
                                    else if (bytesPerSample == 2)
                                    {
                                        short left = Marshal.ReadInt16(framePtr, 0);
                                        short right = channels > 1 ? Marshal.ReadInt16(framePtr, 2) : left;
                                        mono = (left + right) / 65536.0f;
                                    }

                                    ring[ringIdx] = mono;
                                    ringIdx = (ringIdx + 1) % FRAME_SIZE;
                                    sumSq += mono * mono;
                                    sampleCount++;
                                }
                            }

                            capture.ReleaseBuffer(framesAvail);
                        }

                        double instFlux = 0;
                        if (gotSamples && sampleCount > 0)
                        {
                            double rms = Math.Sqrt(sumSq / sampleCount);
                            if (rms > 0.0004)
                            {
                                silentTicks = 0;
                                if (rms > agcPeak) agcPeak = agcPeak * 0.55 + rms * 0.45;
                                else agcPeak = Math.Max(0.018, agcPeak * 0.993);

                                double normRms = Math.Min(1.2, rms / (agcPeak * 0.95));
                                double instLevel = Math.Min(100.0, Math.Pow(normRms, 0.85) * 100.0);
                                smoothLevel = instLevel > smoothLevel
                                    ? smoothLevel * 0.2 + instLevel * 0.8
                                    : smoothLevel * 0.65 + instLevel * 0.35;

                                double[] samples = new double[FRAME_SIZE];
                                for (int i = 0; i < FRAME_SIZE; i++)
                                {
                                    int idx = (ringIdx + i) % FRAME_SIZE;
                                    samples[i] = ring[idx] * window[i];
                                }

                                double normScale = 1.0 / Math.Max(0.018, agcPeak);
                                for (int b = 0; b < NUM_BANDS; b++)
                                {
                                    double coeff = goertzelCoeff[b];
                                    double s0 = 0, s1 = 0, s2 = 0;
                                    for (int i = 0; i < FRAME_SIZE; i++)
                                    {
                                        s0 = samples[i] + coeff * s1 - s2;
                                        s2 = s1;
                                        s1 = s0;
                                    }
                                    double magSq = s1 * s1 + s2 * s2 - coeff * s1 * s2;
                                    double mag = magSq > 0 ? Math.Sqrt(magSq) / (FRAME_SIZE * 0.19) : 0;
                                    double tilt = 1.0 + (b / 15.0) * 3.1;
                                    double lin = mag * normScale * 0.22 * tilt;
                                    // Expand dynamic contrast so quiet moments drop low and beats jump to 95-100%
                                    double gated = Math.Max(0.0, lin - 0.06) / 0.94;
                                    double val = Math.Min(100.0, Math.Pow(gated, 0.88) * 105.0);

                                    if (b <= 7 && val > prevRawBands[b])
                                    {
                                        instFlux += (val - prevRawBands[b]) * (b <= 3 ? 1.5 : 0.8);
                                    }
                                    prevRawBands[b] = val;

                                    smoothBands[b] = val > smoothBands[b]
                                        ? smoothBands[b] * 0.12 + val * 0.88
                                        : smoothBands[b] * 0.56 + val * 0.44;
                                }
                                instFlux = Math.Min(100.0, instFlux * 0.32);
                            }
                            else
                            {
                                DecayAudio(smoothBands, ref smoothLevel, ref silentTicks);
                            }
                        }
                        else
                        {
                            DecayAudio(smoothBands, ref smoothLevel, ref silentTicks);
                        }

                        double bass = (smoothBands[0] + smoothBands[1] + smoothBands[2] + smoothBands[3]) / 4.0;
                        double mid = (smoothBands[4] + smoothBands[5] + smoothBands[6] + smoothBands[7] + smoothBands[8] + smoothBands[9]) / 6.0;
                        double high = (smoothBands[10] + smoothBands[11] + smoothBands[12] + smoothBands[13] + smoothBands[14] + smoothBands[15]) / 6.0;

                        if (beatCooldown > 0) beatCooldown--;
                        bool beat = false;
                        if (beatCooldown == 0 && ((bass > 24.0 && bass > bassAvg * 1.24 + 5.0) || (instFlux > 18.0 && instFlux > fluxAvg * 1.45 + 6.0)))
                        {
                            beat = true;
                            beatCooldown = 3; // ~135ms cooldown for crisp distinct kicks
                        }
                        bassAvg = bassAvg * 0.86 + bass * 0.14;
                        fluxAvg = fluxAvg * 0.85 + instFlux * 0.15;
                        bool active = smoothLevel > 1.5 && silentTicks < 25;

                        string audioJson = BuildAudioJson(active, smoothLevel, bass, mid, high, instFlux, beat, smoothBands);
                        lock (_audioLock) { _latestAudioJson = audioJson; }

                        deviceCheckCounter++;
                        if (deviceCheckCounter >= 50)
                        {
                            deviceCheckCounter = 0;
                            try
                            {
                                IMMDevice currentDev;
                                if (enumerator.GetDefaultAudioEndpoint(0, 1, out currentDev) == 0 && currentDev != null)
                                {
                                    string currentId;
                                    currentDev.GetId(out currentId);
                                    if (!string.IsNullOrEmpty(activeDeviceId) && currentId != activeDeviceId) break;
                                }
                            }
                            catch { }
                        }

                        Thread.Sleep(28);
                    }
                }
                catch
                {
                    Thread.Sleep(1500);
                }
                finally
                {
                    if (audioClient != null)
                    {
                        try { audioClient.Stop(); } catch { }
                    }
                }
            }
        }

        static void DecayAudio(double[] bands, ref double level, ref int silentTicks)
        {
            silentTicks++;
            level *= 0.78;
            if (level < 0.4) level = 0;
            for (int b = 0; b < bands.Length; b++)
            {
                bands[b] *= 0.76;
                if (bands[b] < 0.5) bands[b] = 0;
            }
        }

        static string BuildAudioJson(bool active, double level, double bass, double mid, double high, double flux, bool beat, double[] bands)
        {
            StringBuilder sb = new StringBuilder(180);
            sb.Append("{\"active\":").Append(active ? "true" : "false");
            sb.Append(",\"level\":").Append((int)Math.Round(level));
            sb.Append(",\"bass\":").Append((int)Math.Round(bass));
            sb.Append(",\"mid\":").Append((int)Math.Round(mid));
            sb.Append(",\"high\":").Append((int)Math.Round(high));
            sb.Append(",\"flux\":").Append((int)Math.Round(flux));
            sb.Append(",\"beat\":").Append(beat ? "true" : "false");
            sb.Append(",\"bands\":[");
            for (int i = 0; i < bands.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append((int)Math.Round(bands[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        // ==================== PC System Metrics Sampler ====================
        static void PrimeCounters()
        {
            ReadCpuPercent();
            double rx, tx;
            ReadNetworkSpeedMbps(out rx, out tx);
        }

        static void SamplerLoop()
        {
            int tick = 0;
            GpuStats cachedGpu = ReadNvidiaGpu();
            List<ProcessMemInfo> cachedProcs = ReadTopProcesses();
            double? cachedCpuTemp = null;

            while (_running)
            {
                try
                {
                    double cpuPct = ReadCpuPercent();
                    double ramUsedGb, ramTotalGb, ramPct;
                    ReadMemory(out ramUsedGb, out ramTotalGb, out ramPct);

                    double netDownMbps, netUpMbps;
                    ReadNetworkSpeedMbps(out netDownMbps, out netUpMbps);

                    if (tick % 2 == 0) cachedGpu = ReadNvidiaGpu();
                    if (tick % 3 == 0)
                    {
                        cachedProcs = ReadTopProcesses();
                        cachedCpuTemp = TryReadLibreHardwareMonitorCpuTemp();
                    }

                    List<DiskInfo> disks = ReadDisks();
                    ulong uptimeSec = GetTickCount64() / 1000UL;
                    int processCount = Process.GetProcesses().Length;

                    int volPct;
                    bool volMuted;
                    GetMasterVolume(out volPct, out volMuted);

                    MediaState media;
                    lock (_mediaLock) { media = _mediaState; }

                    string json = BuildMetricsJson(
                        cpuPct,
                        cachedCpuTemp,
                        ramUsedGb,
                        ramTotalGb,
                        ramPct,
                        netDownMbps,
                        netUpMbps,
                        cachedGpu,
                        disks,
                        cachedProcs,
                        uptimeSec,
                        processCount,
                        volPct,
                        volMuted,
                        media
                    );

                    lock (_lock) { _latestJson = json; }
                }
                catch { }

                tick++;
                Thread.Sleep(1000);
            }
        }

        static ulong FileTimeToUlong(FILETIME ft)
        {
            return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
        }

        static double ReadCpuPercent()
        {
            FILETIME idleFt, kernelFt, userFt;
            if (!GetSystemTimes(out idleFt, out kernelFt, out userFt)) return 0.0;

            ulong idle = FileTimeToUlong(idleFt);
            ulong kernel = FileTimeToUlong(kernelFt);
            ulong user = FileTimeToUlong(userFt);

            if (!_hasPrevCpu)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasPrevCpu = true;
                return 0.0;
            }

            ulong idleDelta = idle - _prevIdle;
            ulong kernelDelta = kernel - _prevKernel;
            ulong userDelta = user - _prevUser;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            ulong total = kernelDelta + userDelta;
            if (total == 0) return 0.0;

            double busy = (double)(total - idleDelta) * 100.0 / (double)total;
            if (busy < 0.0) busy = 0.0;
            if (busy > 100.0) busy = 100.0;
            return Math.Round(busy, 1);
        }

        static void ReadMemory(out double usedGb, out double totalGb, out double pct)
        {
            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            if (!GlobalMemoryStatusEx(mem))
            {
                usedGb = 0; totalGb = 0; pct = 0; return;
            }
            double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            totalGb = Math.Round(mem.ullTotalPhys / bytesPerGb, 2);
            double availGb = mem.ullAvailPhys / bytesPerGb;
            usedGb = Math.Round(totalGb - availGb, 2);
            pct = totalGb > 0 ? Math.Round((usedGb / totalGb) * 100.0, 1) : 0;
        }

        static void ReadNetworkSpeedMbps(out double downMbps, out double upMbps)
        {
            long totalRx = 0;
            long totalTx = 0;
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPv4InterfaceStatistics stats = nic.GetIPv4Statistics();
                    totalRx += stats.BytesReceived;
                    totalTx += stats.BytesSent;
                }
            }
            catch { }

            DateTime now = DateTime.UtcNow;
            if (_prevNetTime == DateTime.MinValue)
            {
                _prevNetRx = totalRx; _prevNetTx = totalTx; _prevNetTime = now;
                downMbps = 0; upMbps = 0; return;
            }
            double seconds = (now - _prevNetTime).TotalSeconds;
            if (seconds <= 0.05) seconds = 1.0;

            long rxDelta = totalRx - _prevNetRx;
            long txDelta = totalTx - _prevNetTx;
            if (rxDelta < 0) rxDelta = 0;
            if (txDelta < 0) txDelta = 0;

            _prevNetRx = totalRx; _prevNetTx = totalTx; _prevNetTime = now;
            downMbps = Math.Round((rxDelta * 8.0) / (seconds * 1000000.0), 2);
            upMbps = Math.Round((txDelta * 8.0) / (seconds * 1000000.0), 2);
        }

        class GpuStats
        {
            public bool Available;
            public string Name = "N/A";
            public double UsagePct;
            public double TempC;
            public double VramUsedMb;
            public double VramTotalMb;
            public double PowerW;
            public double PowerLimitW;
            public double FanPct;
            public double CoreClockMhz;
            public double MemClockMhz;
        }

        static GpuStats ReadNvidiaGpu()
        {
            GpuStats gpu = new GpuStats();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "nvidia-smi";
                psi.Arguments = "--query-gpu=name,utilization.gpu,temperature.gpu,memory.used,memory.total,power.draw,power.limit,fan.speed,clocks.gr,clocks.mem --format=csv,noheader,nounits";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return gpu;
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(1500)) { try { p.Kill(); } catch { } return gpu; }
                    if (string.IsNullOrEmpty(output)) return gpu;
                    string firstLine = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
                    string[] cols = firstLine.Split(',');
                    if (cols.Length < 10) return gpu;

                    gpu.Available = true;
                    gpu.Name = cols[0].Trim();
                    gpu.UsagePct = ParseDoubleSafe(cols[1]);
                    gpu.TempC = ParseDoubleSafe(cols[2]);
                    gpu.VramUsedMb = ParseDoubleSafe(cols[3]);
                    gpu.VramTotalMb = ParseDoubleSafe(cols[4]);
                    gpu.PowerW = ParseDoubleSafe(cols[5]);
                    gpu.PowerLimitW = ParseDoubleSafe(cols[6]);
                    gpu.FanPct = ParseDoubleSafe(cols[7]);
                    gpu.CoreClockMhz = ParseDoubleSafe(cols[8]);
                    gpu.MemClockMhz = ParseDoubleSafe(cols[9]);
                }
            }
            catch { }
            return gpu;
        }

        static double ParseDoubleSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            double v;
            if (double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out v)) return v;
            return 0;
        }

        class DiskInfo
        {
            public string Name;
            public string Label;
            public double UsedGb;
            public double TotalGb;
            public double Pct;
        }

        static List<DiskInfo> ReadDisks()
        {
            List<DiskInfo> list = new List<DiskInfo>();
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
                for (int i = 0; i < drives.Length; i++)
                {
                    DriveInfo d = drives[i];
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    double total = Math.Round(d.TotalSize / bytesPerGb, 1);
                    double free = d.AvailableFreeSpace / bytesPerGb;
                    double used = Math.Round(total - free, 1);
                    double pct = total > 0 ? Math.Round((used / total) * 100.0, 1) : 0;

                    DiskInfo info = new DiskInfo();
                    info.Name = d.Name.TrimEnd('\\');
                    info.Label = !_showDiskLabels ? "Disco Local" : (string.IsNullOrEmpty(d.VolumeLabel) ? "Disco Local" : d.VolumeLabel);
                    info.UsedGb = used;
                    info.TotalGb = total;
                    info.Pct = pct;
                    list.Add(info);
                }
            }
            catch { }
            return list;
        }

        class ProcessMemInfo
        {
            public string Name;
            public double MemMb;
        }

        static List<ProcessMemInfo> ReadTopProcesses()
        {
            List<ProcessMemInfo> list = new List<ProcessMemInfo>();
            if (_hideProcesses) return list;
            try
            {
                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        double mb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1);
                        if (mb < 10) continue;
                        ProcessMemInfo item = new ProcessMemInfo();
                        item.Name = p.ProcessName;
                        item.MemMb = mb;
                        list.Add(item);
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
                list.Sort(delegate(ProcessMemInfo a, ProcessMemInfo b) { return b.MemMb.CompareTo(a.MemMb); });
                if (list.Count > 6) list.RemoveRange(6, list.Count - 6);
            }
            catch { }
            return list;
        }

        static double? TryReadLibreHardwareMonitorCpuTemp()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8085/data.json");
                req.Timeout = 250;
                req.ReadWriteTimeout = 250;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader reader = new StreamReader(resp.GetResponseStream()))
                {
                    string json = reader.ReadToEnd();
                    int pkgIdx = json.IndexOf("CPU Package", StringComparison.OrdinalIgnoreCase);
                    if (pkgIdx < 0) pkgIdx = json.IndexOf("Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase);
                    if (pkgIdx < 0) pkgIdx = json.IndexOf("Core Average", StringComparison.OrdinalIgnoreCase);
                    if (pkgIdx >= 0)
                    {
                        int valIdx = json.IndexOf("\"Value\"", pkgIdx, StringComparison.OrdinalIgnoreCase);
                        if (valIdx >= 0 && valIdx - pkgIdx < 250)
                        {
                            int colon = json.IndexOf(':', valIdx);
                            int quote1 = json.IndexOf('"', colon + 1);
                            int quote2 = json.IndexOf('"', quote1 + 1);
                            if (quote1 >= 0 && quote2 > quote1)
                            {
                                string raw = json.Substring(quote1 + 1, quote2 - quote1 - 1);
                                string num = "";
                                for (int i = 0; i < raw.Length; i++)
                                {
                                    char c = raw[i];
                                    if ((c >= '0' && c <= '9') || c == '.' || c == ',') num += (c == ',' ? '.' : c);
                                    else if (num.Length > 0) break;
                                }
                                double temp;
                                if (double.TryParse(num, NumberStyles.Any, CultureInfo.InvariantCulture, out temp))
                                    return Math.Round(temp, 1);
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        static string ReadCpuName()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("ProcessorNameString");
                        if (val != null) return val.ToString().Trim();
                    }
                }
            }
            catch { }
            return "CPU (" + Environment.ProcessorCount + " threads)";
        }

        class EndpointEntry
        {
            public string Ip;
            public string Kind;
            public string AdapterName;
            public bool IsUsb;
        }

        static bool IsUsbAdapterText(string name, string desc, string ip)
        {
            string combined = ((name ?? "") + " " + (desc ?? "")).ToLowerInvariant();
            if (combined.IndexOf("apple mobile", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("iphone", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("ipad", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("android", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("rndis", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("remote ndis", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("usb", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("cdc", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("ncm", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(ip) &&
                (ip.StartsWith("172.20.10.", StringComparison.Ordinal) ||
                 ip.StartsWith("192.168.42.", StringComparison.Ordinal)))
            {
                return true;
            }
            return false;
        }

        static List<EndpointEntry> GetLocalEndpoints(bool refreshUsbSet)
        {
            List<EndpointEntry> usbList = new List<EndpointEntry>();
            List<EndpointEntry> otherList = new List<EndpointEntry>();
            HashSet<string> seenIps = new HashSet<string>();
            HashSet<string> newUsbIps = new HashSet<string>();

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    IPInterfaceProperties props = nic.GetIPProperties();
                    for (int j = 0; j < props.UnicastAddresses.Count; j++)
                    {
                        UnicastIPAddressInformation addr = props.UnicastAddresses[j];
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ipStr = addr.Address.ToString();
                        if (seenIps.Contains(ipStr)) continue;

                        bool isUsb = IsUsbAdapterText(nic.Name, nic.Description, ipStr);
                        bool isLinkLocal = ipStr.StartsWith("169.254.", StringComparison.Ordinal);

                        // Keep link-local 169.254.x.x ONLY for USB or direct wired Ethernet adapters
                        if (isLinkLocal && !isUsb && nic.NetworkInterfaceType != NetworkInterfaceType.Ethernet)
                            continue;

                        seenIps.Add(ipStr);
                        EndpointEntry ep = new EndpointEntry();
                        ep.Ip = ipStr;
                        ep.IsUsb = isUsb;
                        ep.AdapterName = string.IsNullOrEmpty(nic.Description) ? nic.Name : nic.Description;

                        if (isUsb)
                        {
                            ep.Kind = "USB Cable";
                            newUsbIps.Add(ipStr);
                            usbList.Add(ep);
                        }
                        else if (ipStr.StartsWith("192.168.137.", StringComparison.Ordinal))
                        {
                            ep.Kind = "Hotspot PC";
                            otherList.Add(ep);
                        }
                        else if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                        {
                            ep.Kind = isLinkLocal ? "Cable Directo" : "Ethernet LAN";
                            otherList.Add(ep);
                        }
                        else
                        {
                            ep.Kind = "Wi-Fi";
                            otherList.Add(ep);
                        }
                    }
                }
            }
            catch { }

            if (refreshUsbSet)
            {
                lock (_usbLock) { _usbIps = newUsbIps; }
            }

            usbList.AddRange(otherList);
            return usbList;
        }

        static string DetectClientTransport(TcpClient client)
        {
            try
            {
                IPEndPoint localEp = client.Client.LocalEndPoint as IPEndPoint;
                if (localEp != null && localEp.Address != null)
                {
                    if (IPAddress.IsLoopback(localEp.Address)) return "USB-Local";
                    string localIp = localEp.Address.ToString();
                    if (localIp.StartsWith("172.20.10.", StringComparison.Ordinal) ||
                        localIp.StartsWith("192.168.42.", StringComparison.Ordinal)) return "USB";
                    lock (_usbLock)
                    {
                        if (_usbIps.Contains(localIp)) return "USB";
                    }
                }
            }
            catch { }
            return "LAN";
        }

        static void UsbWatcherLoop()
        {
            HashSet<string> announcedUsb = new HashSet<string>();
            lock (_usbLock)
            {
                foreach (string ip in _usbIps) announcedUsb.Add(ip);
            }

            while (_running)
            {
                Thread.Sleep(3000);
                try
                {
                    List<EndpointEntry> current = GetLocalEndpoints(true);
                    for (int i = 0; i < current.Count; i++)
                    {
                        EndpointEntry ep = current[i];
                        if (ep.IsUsb && !announcedUsb.Contains(ep.Ip))
                        {
                            announcedUsb.Add(ep.Ip);
                            Console.WriteLine("");
                            Console.WriteLine("  [USB DETECTADO] " + ep.AdapterName);
                            Console.WriteLine("  -> Abre por cable en tu iPad o Android: http://" + ep.Ip + ":" + _serverPort + "/");
                            Console.WriteLine("");
                        }
                    }
                }
                catch { }
            }
        }

        // ==================== Spacedesk USB Screen Auto-Detector & Kiosk Launcher ====================
        static string CleanDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            int nul = raw.IndexOf('\0');
            string s = nul >= 0 ? raw.Substring(0, nul) : raw;
            return s.Trim().ToUpperInvariant();
        }

        static Dictionary<string, string> ReadDisplayAdapterDescriptions()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    DISPLAY_DEVICEW dd = new DISPLAY_DEVICEW();
                    dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICEW));
                    if (!EnumDisplayDevicesW(null, i, ref dd, 0)) break;
                    string name = CleanDisplayName(dd.DeviceName);
                    if (string.IsNullOrEmpty(name)) continue;
                    string desc = (dd.DeviceString ?? "").Trim();

                    DISPLAY_DEVICEW mon = new DISPLAY_DEVICEW();
                    mon.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICEW));
                    if (EnumDisplayDevicesW(dd.DeviceName, 0, ref mon, 0) && !string.IsNullOrEmpty(mon.DeviceString))
                    {
                        desc = desc + " | " + mon.DeviceString.Trim();
                    }
                    map[name] = desc;
                }
            }
            catch { }
            return map;
        }

        static bool IsIpad4By3Resolution(int w, int h)
        {
            if (w <= 0 || h <= 0) return false;
            double ratio = w >= h ? ((double)w / (double)h) : ((double)h / (double)w);
            return Math.Abs(ratio - (4.0 / 3.0)) < 0.045;
        }

        static Screen FindSpacedeskIpadScreen(HashSet<string> baselineDisplays, bool allowAnyNonPrimaryFallback, out string reason)
        {
            reason = "";
            try
            {
                Screen[] screens = Screen.AllScreens;
                if (screens == null || screens.Length <= 1) return null;

                Dictionary<string, string> adapters = ReadDisplayAdapterDescriptions();

                // 1) Exact Spacedesk / Virtual USB display driver match
                for (int i = 0; i < screens.Length; i++)
                {
                    Screen s = screens[i];
                    if (s.Primary) continue;
                    string dev = CleanDisplayName(s.DeviceName);
                    string desc;
                    if (adapters.TryGetValue(dev, out desc) && !string.IsNullOrEmpty(desc))
                    {
                        string low = desc.ToLowerInvariant();
                        if (low.IndexOf("spacedesk", StringComparison.Ordinal) >= 0 ||
                            low.IndexOf("virtual display", StringComparison.Ordinal) >= 0 ||
                            low.IndexOf("indirect display", StringComparison.Ordinal) >= 0)
                        {
                            reason = desc;
                            return s;
                        }
                    }
                }

                // 2) Newly hot-plugged display after MonitorServer booted
                if (baselineDisplays != null)
                {
                    for (int i = 0; i < screens.Length; i++)
                    {
                        Screen s = screens[i];
                        if (s.Primary) continue;
                        string dev = CleanDisplayName(s.DeviceName);
                        if (!baselineDisplays.Contains(dev))
                        {
                            reason = "Nueva pantalla USB conectada (" + s.Bounds.Width + "x" + s.Bounds.Height + ")";
                            return s;
                        }
                    }
                }

                // 3) Non-primary monitor with iPad 4:3 aspect ratio (e.g. 1024x768, 2048x1536, 1440x1080)
                for (int i = 0; i < screens.Length; i++)
                {
                    Screen s = screens[i];
                    if (s.Primary) continue;
                    if (IsIpad4By3Resolution(s.Bounds.Width, s.Bounds.Height))
                    {
                        reason = "Pantalla iPad 4:3 (" + s.Bounds.Width + "x" + s.Bounds.Height + ")";
                        return s;
                    }
                }

                // 4) Manual [I] key fallback: last secondary screen
                if (allowAnyNonPrimaryFallback)
                {
                    for (int i = screens.Length - 1; i >= 0; i--)
                    {
                        if (!screens[i].Primary)
                        {
                            reason = "Pantalla secundaria (" + screens[i].Bounds.Width + "x" + screens[i].Bounds.Height + ")";
                            return screens[i];
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        static IntPtr FindExistingKioskWindow()
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    StringBuilder sb = new StringBuilder(256);
                    int len = GetWindowTextW(hWnd, sb, sb.Capacity);
                    if (len > 0)
                    {
                        string title = sb.ToString();
                        if (title.IndexOf(KIOSK_TITLE, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            found = hWnd;
                            return false;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        static void SnapWindowBorderlessToBounds(IntPtr hWnd, Rectangle b)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                const int GWL_STYLE = -16;
                const int WS_CAPTION = 0x00C00000;
                const int WS_THICKFRAME = 0x00040000;
                const uint SWP_NOZORDER = 0x0004;
                const uint SWP_NOACTIVATE = 0x0010;
                const uint SWP_FRAMECHANGED = 0x0020;
                const uint SWP_SHOWWINDOW = 0x0040;

                ShowWindow(hWnd, 9); // SW_RESTORE
                int style = GetWindowLong(hWnd, GWL_STYLE);
                style &= ~(WS_CAPTION | WS_THICKFRAME);
                SetWindowLong(hWnd, GWL_STYLE, style);
                SetWindowPos(hWnd, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
            }
            catch { }
        }

        static string FindChromiumBrowserExe()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
                Path.Combine(localApp, @"BraveSoftware\Brave-Browser\Application\brave.exe"),
                @"C:\Program Files\Google\Chrome\Application\chrome.exe"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return "";
        }

        static readonly object _kioskLock = new object();
        static double _activeKioskScale = 0;

        static void OpenOrMoveDashboardOnScreen(Screen targetScreen, string reason)
        {
            if (targetScreen == null) return;
            lock (_kioskLock)
            {
                Rectangle b = targetScreen.Bounds;
                int longerSide = Math.Max(b.Width, b.Height);
                double desiredScale = longerSide >= 1200 ? Math.Round(longerSide / 1024.0, 2) : 1.0;

                Console.WriteLine("");
                Console.WriteLine("  [PANTALLA IPAD USB] " + reason + " en (" + b.X + "," + b.Y + " " + b.Width + "x" + b.Height + " | Escala HiDPI " + desiredScale.ToString("0.##", CultureInfo.InvariantCulture) + "x)");

                IntPtr existing = FindExistingKioskWindow();
                if (existing != IntPtr.Zero)
                {
                    if (_activeKioskScale > 0 && Math.Abs(_activeKioskScale - desiredScale) < 0.05)
                    {
                        SnapWindowBorderlessToBounds(existing, b);
                        Console.WriteLine("  -> Ventana del monitor ajustada a pantalla completa en tu iPad.");
                        return;
                    }
                    // Resolution / Retina scale changed: close old window so Chromium relaunches at crisp new DPI
                    try
                    {
                        PostMessageW(existing, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                        Thread.Sleep(450);
                    }
                    catch { }
                }

                string browserExe = FindChromiumBrowserExe();
                if (string.IsNullOrEmpty(browserExe))
                {
                    Console.WriteLine("  -> Abre http://127.0.0.1:" + _serverPort + "/ y arrastralo a la pantalla del iPad.");
                    return;
                }

                string profileDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iPadMonitorUsbKiosk");
                try { if (!Directory.Exists(profileDir)) Directory.CreateDirectory(profileDir); } catch { }

                string url = "http://127.0.0.1:" + _serverPort + "/";
                string scaleArg = desiredScale > 1.04
                    ? (" --high-dpi-support=1 --force-device-scale-factor=" + desiredScale.ToString("0.##", CultureInfo.InvariantCulture))
                    : "";
                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "--user-data-dir=\"{0}\" --no-first-run --no-default-browser-check --disable-session-crashed-bubble --force-color-profile=srgb{1} --app=\"{2}\" --window-position={3},{4} --window-size={5},{6}",
                    profileDir, scaleArg, url, b.X, b.Y, b.Width, b.Height
                );

                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = browserExe;
                    psi.Arguments = args;
                    psi.UseShellExecute = false;
                    Process.Start(psi);

                    for (int attempt = 0; attempt < 26; attempt++)
                    {
                        Thread.Sleep(160);
                        IntPtr hWnd = FindExistingKioskWindow();
                        if (hWnd != IntPtr.Zero)
                        {
                            Thread.Sleep(180);
                            SnapWindowBorderlessToBounds(hWnd, b);
                            _activeKioskScale = desiredScale;
                            Console.WriteLine("  -> Monitor abierto automaticamente en la pantalla USB de tu iPad!");
                            return;
                        }
                    }
                }
                catch { }
            }
        }

        static void SpacedeskWatcherLoop()
        {
            HashSet<string> baseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Screen[] initScreens = Screen.AllScreens;
                for (int i = 0; i < initScreens.Length; i++)
                {
                    baseline.Add(CleanDisplayName(initScreens[i].DeviceName));
                }
            }
            catch { }

            string lastPlacedGeometry = "";
            Thread.Sleep(900);

            while (_running)
            {
                try
                {
                    string reason;
                    Screen ipadScreen = FindSpacedeskIpadScreen(baseline, false, out reason);
                    if (ipadScreen != null)
                    {
                        Rectangle b = ipadScreen.Bounds;
                        string geom = CleanDisplayName(ipadScreen.DeviceName) + "|" + b.X + "," + b.Y + "," + b.Width + "," + b.Height;
                        if (geom != lastPlacedGeometry)
                        {
                            lastPlacedGeometry = geom;
                            OpenOrMoveDashboardOnScreen(ipadScreen, reason);
                        }
                    }
                    else
                    {
                        lastPlacedGeometry = "";
                        // Update baseline if non-iPad monitors changed while disconnected
                        Screen[] cur = Screen.AllScreens;
                        if (cur.Length < baseline.Count)
                        {
                            baseline.Clear();
                            for (int i = 0; i < cur.Length; i++) baseline.Add(CleanDisplayName(cur[i].DeviceName));
                        }
                    }
                }
                catch { }
                Thread.Sleep(2200);
            }
        }

        // ==================== Android ADB USB Reverse Tunnel (60 FPS over USB) ====================
        static string FindAdbExecutable()
        {
            try
            {
                string envAdb = Environment.GetEnvironmentVariable("ADB_PATH");
                if (!string.IsNullOrEmpty(envAdb) && File.Exists(envAdb)) return envAdb;

                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;

                string[] candidates = new string[]
                {
                    Path.Combine(baseDir, @"platform-tools\adb.exe"),
                    Path.Combine(baseDir, @"..\xiaomi-diag\platform-tools\adb.exe"),
                    Path.Combine(localApp, @"Android\Sdk\platform-tools\adb.exe"),
                    Path.Combine(userProf, @"scoop\apps\adb\current\platform-tools\adb.exe"),
                    @"C:\Android\platform-tools\adb.exe"
                };

                for (int i = 0; i < candidates.Length; i++)
                {
                    try
                    {
                        string full = Path.GetFullPath(candidates[i]);
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }

                string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                string[] dirs = pathEnv.Split(';');
                for (int i = 0; i < dirs.Length; i++)
                {
                    string d = (dirs[i] ?? "").Trim();
                    if (string.IsNullOrEmpty(d)) continue;
                    try
                    {
                        string p = Path.Combine(d, "adb.exe");
                        if (File.Exists(p)) return p;
                    }
                    catch { }
                }
            }
            catch { }
            return "";
        }

        static string RunAdbCommand(string adbExe, string arguments, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = adbExe;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    return stdout ?? "";
                }
            }
            catch
            {
                return "";
            }
        }

        static int SetupAndroidUsbTunnel(bool openBrowserOnPhone, HashSet<string> alreadyBridged, bool verboseWhenEmpty)
        {
            string adbExe = FindAdbExecutable();
            if (string.IsNullOrEmpty(adbExe))
            {
                if (verboseWhenEmpty)
                {
                    Console.WriteLine("  [ANDROID USB] No se encontro adb.exe. Usa Wi-Fi, Anclaje USB (RNDIS) o instala Android Platform Tools.");
                }
                return 0;
            }

            string devOut = RunAdbCommand(adbExe, "devices", 4500);
            string[] lines = devOut.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int connected = 0;
            HashSet<string> activeNow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || ln.StartsWith("*"))
                    continue;

                string[] cols = ln.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length >= 2 && string.Equals(cols[1], "device", StringComparison.OrdinalIgnoreCase))
                {
                    string serial = cols[0];
                    activeNow.Add(serial);
                    connected++;

                    bool isNew = (alreadyBridged == null) || !alreadyBridged.Contains(serial);
                    if (isNew)
                    {
                        RunAdbCommand(adbExe, "-s " + serial + " reverse tcp:" + _serverPort + " tcp:" + _serverPort, 4000);
                        if (alreadyBridged != null) alreadyBridged.Add(serial);
                        Console.WriteLine("");
                        Console.WriteLine("  [ANDROID USB ADB] Tunel USB 60 FPS activo en dispositivo '" + serial + "'");
                        Console.WriteLine("  -> URL USB en Android: http://127.0.0.1:" + _serverPort + "/");
                        if (openBrowserOnPhone)
                        {
                            RunAdbCommand(adbExe, "-s " + serial + " shell am start -a android.intent.action.VIEW -d http://127.0.0.1:" + _serverPort + "/", 4000);
                            Console.WriteLine("  -> Monitor abierto automaticamente en el navegador de tu Android!");
                        }
                    }
                }
                else if (cols.Length >= 2 && string.Equals(cols[1], "unauthorized", StringComparison.OrdinalIgnoreCase) && verboseWhenEmpty)
                {
                    Console.WriteLine("  [ANDROID USB] Dispositivo '" + cols[0] + "' detectado pero pendiente de autorizar Depuracion USB en su pantalla.");
                }
            }

            if (alreadyBridged != null)
            {
                alreadyBridged.IntersectWith(activeNow);
            }

            if (connected == 0 && verboseWhenEmpty)
            {
                Console.WriteLine("  [ANDROID USB] No hay telefonos/tablets Android con Depuracion USB conectados en este momento.");
            }
            return connected;
        }

        static void AndroidAdbWatcherLoop()
        {
            HashSet<string> bridged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SetupAndroidUsbTunnel(true, bridged, true);
            while (_running)
            {
                Thread.Sleep(4000);
                try
                {
                    SetupAndroidUsbTunnel(true, bridged, false);
                }
                catch { }
            }
        }

        static void ConsoleShortcutLoop()
        {
            while (_running)
            {
                try
                {
                    if (Console.KeyAvailable)
                    {
                        ConsoleKeyInfo key = Console.ReadKey(true);
                        if (key.Key == ConsoleKey.I)
                        {
                            string reason;
                            Screen s = FindSpacedeskIpadScreen(null, true, out reason);
                            if (s != null)
                            {
                                OpenOrMoveDashboardOnScreen(s, reason);
                            }
                            else
                            {
                                Console.WriteLine("  [AVISO] Aún no se detecta la pantalla de Spacedesk. Abre 'spacedesk' en el iPad y toca Connect.");
                            }
                        }
                        else if (key.Key == ConsoleKey.A)
                        {
                            SetupAndroidUsbTunnel(true, null, true);
                        }
                    }
                }
                catch
                {
                    // Standard input redirected (headless/daemon mode): exit shortcut loop quietly
                    return;
                }
                Thread.Sleep(250);
            }
        }

        static string BuildMetricsJson(
            double cpuPct,
            double? cpuTempC,
            double ramUsedGb,
            double ramTotalGb,
            double ramPct,
            double netDownMbps,
            double netUpMbps,
            GpuStats gpu,
            List<DiskInfo> disks,
            List<ProcessMemInfo> procs,
            ulong uptimeSec,
            int processCount,
            int volPct,
            bool volMuted,
            MediaState media)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;

            StringBuilder sb = new StringBuilder(2048);
            string displayHost = _showHostname ? Environment.MachineName : "Mi PC";
            sb.Append("{");
            sb.Append("\"ready\":true,");
            sb.Append("\"host\":\"").Append(EscapeJson(displayHost)).Append("\",");
            sb.Append("\"time\":\"").Append(DateTime.Now.ToString("HH:mm:ss", inv)).Append("\",");
            sb.Append("\"uptimeSec\":").Append(uptimeSec).Append(",");
            sb.Append("\"processCount\":").Append(processCount).Append(",");

            sb.Append("\"volume\":{\"level\":").Append(volPct).Append(",\"muted\":").Append(volMuted ? "true" : "false").Append("},");

            sb.Append("\"cpu\":{");
            sb.Append("\"name\":\"").Append(EscapeJson(_cpuName)).Append("\",");
            sb.Append("\"cores\":").Append(Environment.ProcessorCount).Append(",");
            sb.Append("\"pct\":").Append(cpuPct.ToString("0.0", inv)).Append(",");
            sb.Append("\"tempC\":").Append(cpuTempC.HasValue ? cpuTempC.Value.ToString("0.0", inv) : "null");
            sb.Append("},");

            sb.Append("\"ram\":{");
            sb.Append("\"usedGb\":").Append(ramUsedGb.ToString("0.00", inv)).Append(",");
            sb.Append("\"totalGb\":").Append(ramTotalGb.ToString("0.00", inv)).Append(",");
            sb.Append("\"pct\":").Append(ramPct.ToString("0.0", inv));
            sb.Append("},");

            sb.Append("\"net\":{");
            sb.Append("\"downMbps\":").Append(netDownMbps.ToString("0.00", inv)).Append(",");
            sb.Append("\"upMbps\":").Append(netUpMbps.ToString("0.00", inv));
            sb.Append("},");

            sb.Append("\"gpu\":{");
            sb.Append("\"available\":").Append(gpu.Available ? "true" : "false").Append(",");
            sb.Append("\"name\":\"").Append(EscapeJson(gpu.Name)).Append("\",");
            sb.Append("\"pct\":").Append(gpu.UsagePct.ToString("0.0", inv)).Append(",");
            sb.Append("\"tempC\":").Append(gpu.TempC.ToString("0.0", inv)).Append(",");
            sb.Append("\"vramUsedMb\":").Append(gpu.VramUsedMb.ToString("0", inv)).Append(",");
            sb.Append("\"vramTotalMb\":").Append(gpu.VramTotalMb.ToString("0", inv)).Append(",");
            sb.Append("\"powerW\":").Append(gpu.PowerW.ToString("0.0", inv)).Append(",");
            sb.Append("\"powerLimitW\":").Append(gpu.PowerLimitW.ToString("0.0", inv)).Append(",");
            sb.Append("\"fanPct\":").Append(gpu.FanPct.ToString("0", inv)).Append(",");
            sb.Append("\"coreClockMhz\":").Append(gpu.CoreClockMhz.ToString("0", inv)).Append(",");
            sb.Append("\"memClockMhz\":").Append(gpu.MemClockMhz.ToString("0", inv));
            sb.Append("},");

            sb.Append("\"media\":{");
            sb.Append("\"available\":").Append(media.Available ? "true" : "false").Append(",");
            sb.Append("\"app\":\"").Append(EscapeJson(media.App)).Append("\",");
            sb.Append("\"status\":\"").Append(EscapeJson(media.Status)).Append("\",");
            sb.Append("\"title\":\"").Append(EscapeJson(media.Title)).Append("\",");
            sb.Append("\"artist\":\"").Append(EscapeJson(media.Artist)).Append("\",");
            sb.Append("\"album\":\"").Append(EscapeJson(media.Album)).Append("\",");
            sb.Append("\"hasThumb\":").Append(media.HasThumb ? "true" : "false").Append(",");
            sb.Append("\"thumbKey\":\"").Append(EscapeJson(media.ThumbKey)).Append("\",");
            sb.Append("\"posSec\":").Append(media.PosSec.ToString("0.0", inv)).Append(",");
            sb.Append("\"durSec\":").Append(media.DurSec.ToString("0.0", inv)).Append(",");
            sb.Append("\"canSeek\":").Append(media.CanSeek ? "true" : "false");
            sb.Append("},");

            sb.Append("\"disks\":[");
            for (int i = 0; i < disks.Count; i++)
            {
                if (i > 0) sb.Append(",");
                DiskInfo d = disks[i];
                sb.Append("{");
                sb.Append("\"name\":\"").Append(EscapeJson(d.Name)).Append("\",");
                sb.Append("\"label\":\"").Append(EscapeJson(d.Label)).Append("\",");
                sb.Append("\"usedGb\":").Append(d.UsedGb.ToString("0.0", inv)).Append(",");
                sb.Append("\"totalGb\":").Append(d.TotalGb.ToString("0.0", inv)).Append(",");
                sb.Append("\"pct\":").Append(d.Pct.ToString("0.0", inv));
                sb.Append("}");
            }
            sb.Append("],");

            sb.Append("\"processes\":[");
            for (int i = 0; i < procs.Count; i++)
            {
                if (i > 0) sb.Append(",");
                ProcessMemInfo p = procs[i];
                sb.Append("{");
                sb.Append("\"name\":\"").Append(EscapeJson(p.Name)).Append("\",");
                sb.Append("\"memMb\":").Append(p.MemMb.ToString("0.0", inv));
                sb.Append("}");
            }
            sb.Append("]");

            sb.Append("}");
            return sb.ToString();
        }

        static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
