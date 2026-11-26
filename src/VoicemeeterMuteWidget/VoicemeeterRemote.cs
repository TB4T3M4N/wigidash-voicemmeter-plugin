using Microsoft.Win32;
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace VoicemeeterMuteWidget
{
    /// <summary>
    /// Thin interop layer over the Voicemeeter Remote API (VoicemeeterRemote.h,
    /// https://github.com/vburel2018/Voicemeeter-SDK).
    ///
    /// The DLL is found the same way the SDK examples do it: read the
    /// "UninstallString" value of the uninstall key
    /// "VB:Voicemeeter {17359A74-1236-5467}" and use its folder. The functions are
    /// bound with GetProcAddress (as in the SDK example InitializeDLLInterfaces), so the
    /// same build works in a 64-bit process (VoicemeeterRemote64.dll) and in a
    /// 32-bit process (VoicemeeterRemote.dll).
    ///
    /// Thread rule (from the SDK): call these functions from ONE thread only.
    /// Only <see cref="VoicemeeterClient"/> calls this class, from its worker thread.
    /// </summary>
    /// <summary>The API calls the client uses. Lets the worker logic be tested with a fake.</summary>
    internal interface IVoicemeeterApi
    {
        bool IsLoaded { get; }
        bool HasMacroButtonApi { get; }
        bool TryLoad(out string error);
        int Login();
        int Logout();
        int IsParametersDirty();
        int GetParameterFloat(string name, out float value);
        int SetParameterFloat(string name, float value);
        int MacroButtonIsDirty();
        int MacroButtonGetStatus(int button, out float value, int bitMode);
        int MacroButtonSetStatus(int button, float value, int bitMode);
    }

    internal sealed class VoicemeeterRemote : IVoicemeeterApi
    {
        // ---- Return codes and constants from VoicemeeterRemote.h ----
        public const int ResultOk = 0;
        public const int LoginOkAppNotLaunched = 1;
        public const int LoginUnexpected = -2;     // VBVMR_Login: "logout was expected before"
        public const int NoServer = -2;            // IsParametersDirty / Get / Set: "no server"
        public const int UnknownParameter = -3;

        public const int MacroButtonModeDefault = 0x00000000;   // PUSH or RELEASE button
        public const int MacroButtonModeStateOnly = 0x00000002; // change displayed state only
        public const int MacroButtonModeTrigger = 0x00000003;   // change trigger state

        private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private const string VoicemeeterUninstallKey = "VB:Voicemeeter {17359A74-1236-5467}";

        // ---- Native delegate types. C "long" on Windows is 32-bit, so it maps to int. ----
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int NoArgFn();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetVoicemeeterTypeFn(out int type);

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        private delegate int GetParameterFloatFn([MarshalAs(UnmanagedType.LPStr)] string paramName, out float value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        private delegate int SetParameterFloatFn([MarshalAs(UnmanagedType.LPStr)] string paramName, float value);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MacroButtonGetStatusFn(int logicalButton, out float value, int bitMode);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MacroButtonSetStatusFn(int logicalButton, float value, int bitMode);

        // ---- kernel32 ----
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string fileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        private IntPtr _module = IntPtr.Zero;

        private NoArgFn _login;
        private NoArgFn _logout;
        private NoArgFn _isParametersDirty;
        private GetVoicemeeterTypeFn _getVoicemeeterType;
        private GetParameterFloatFn _getParameterFloat;
        private SetParameterFloatFn _setParameterFloat;
        private NoArgFn _macroButtonIsDirty;               // optional (Voicemeeter 3.0.1.4 / 2.0.5.4 / 1.0.7.4 and later)
        private MacroButtonGetStatusFn _macroButtonGetStatus; // optional
        private MacroButtonSetStatusFn _macroButtonSetStatus; // optional

        public bool IsLoaded => _module != IntPtr.Zero;
        public bool HasMacroButtonApi => _macroButtonIsDirty != null && _macroButtonGetStatus != null && _macroButtonSetStatus != null;
        public string LoadedPath { get; private set; }

        public static string DllFileName => Environment.Is64BitProcess ? "VoicemeeterRemote64.dll" : "VoicemeeterRemote.dll";

        /// <summary>Find the Voicemeeter install folder from the registry (same method as the SDK examples).</summary>
        public static string FindInstallFolder()
        {
            string keyPath = UninstallRoot + "\\" + VoicemeeterUninstallKey;

            // The SDK first opens the key normally, then forces the 32-bit registry view.
            foreach (RegistryView view in new[] { RegistryView.Default, RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey key = hklm.OpenSubKey(keyPath, false))
                    {
                        string uninstall = key?.GetValue("UninstallString") as string;
                        string folder = FolderFromUninstallString(uninstall);
                        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                            return folder;
                    }
                }
                catch
                {
                    // Try the next view.
                }
            }

            // Fallback: default install folders.
            foreach (string baseDir in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
                     })
            {
                if (string.IsNullOrEmpty(baseDir)) continue;
                string candidate = Path.Combine(baseDir, "VB", "Voicemeeter");
                if (File.Exists(Path.Combine(candidate, DllFileName)))
                    return candidate;
            }

            return null;
        }

        /// <summary>
        /// Same as RemoveNameInPath() in the SDK example: strip the file name from the
        /// uninstaller path. Also handles a quoted path and trailing arguments.
        /// </summary>
        internal static string FolderFromUninstallString(string uninstall)
        {
            if (string.IsNullOrWhiteSpace(uninstall)) return null;
            string s = uninstall.Trim();

            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                s = end > 1 ? s.Substring(1, end - 1) : s.Trim('"');
            }
            else
            {
                int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exe > 0) s = s.Substring(0, exe + 4);
            }

            int slash = s.LastIndexOf('\\');
            return slash > 0 ? s.Substring(0, slash) : null;
        }

        /// <summary>Load the DLL and bind the functions. Safe to call again after a failure.</summary>
        public bool TryLoad(out string error)
        {
            error = null;
            if (IsLoaded) return true;

            string folder = FindInstallFolder();
            if (folder == null)
            {
                error = "Voicemeeter is not installed (registry key not found).";
                return false;
            }

            string path = Path.Combine(folder, DllFileName);
            if (!File.Exists(path))
            {
                error = "File not found: " + path;
                return false;
            }

            IntPtr module = LoadLibraryW(path);
            if (module == IntPtr.Zero)
            {
                error = "LoadLibrary failed for " + path + " (Win32 error " + Marshal.GetLastWin32Error() + ").";
                return false;
            }

            try
            {
                _login = Bind<NoArgFn>(module, "VBVMR_Login", true);
                _logout = Bind<NoArgFn>(module, "VBVMR_Logout", true);
                _isParametersDirty = Bind<NoArgFn>(module, "VBVMR_IsParametersDirty", true);
                _getVoicemeeterType = Bind<GetVoicemeeterTypeFn>(module, "VBVMR_GetVoicemeeterType", true);
                _getParameterFloat = Bind<GetParameterFloatFn>(module, "VBVMR_GetParameterFloat", true);
                _setParameterFloat = Bind<SetParameterFloatFn>(module, "VBVMR_SetParameterFloat", true);
                _macroButtonIsDirty = Bind<NoArgFn>(module, "VBVMR_MacroButton_IsDirty", false);
                _macroButtonGetStatus = Bind<MacroButtonGetStatusFn>(module, "VBVMR_MacroButton_GetStatus", false);
                _macroButtonSetStatus = Bind<MacroButtonSetStatusFn>(module, "VBVMR_MacroButton_SetStatus", false);
            }
            catch (Exception ex)
            {
                // Keep the module loaded (freeing it is not needed); report the error.
                error = ex.Message;
                return false;
            }

            _module = module;
            LoadedPath = path;
            return true;
        }

        private static T Bind<T>(IntPtr module, string name, bool required) where T : class
        {
            IntPtr fn = GetProcAddress(module, name);
            if (fn == IntPtr.Zero)
            {
                if (required) throw new EntryPointNotFoundException(name + " not found in Voicemeeter Remote DLL.");
                return null;
            }
            return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
        }

        // ---- API wrappers ----
        public int Login() => _login();
        public int Logout() => _logout();
        public int IsParametersDirty() => _isParametersDirty();

        public int GetVoicemeeterType(out int type) => _getVoicemeeterType(out type);

        public int GetParameterFloat(string name, out float value) => _getParameterFloat(name, out value);
        public int SetParameterFloat(string name, float value) => _setParameterFloat(name, value);

        /// <summary>Returns 0 when the Macro Button API is not available.</summary>
        public int MacroButtonIsDirty() => _macroButtonIsDirty != null ? _macroButtonIsDirty() : 0;

        public int MacroButtonGetStatus(int button, out float value, int bitMode)
        {
            value = 0f;
            return _macroButtonGetStatus != null ? _macroButtonGetStatus(button, out value, bitMode) : -1;
        }

        public int MacroButtonSetStatus(int button, float value, int bitMode)
            => _macroButtonSetStatus != null ? _macroButtonSetStatus(button, value, bitMode) : -1;
    }
}
