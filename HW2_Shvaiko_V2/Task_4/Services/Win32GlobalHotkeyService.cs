using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Task_4.Models;

namespace Task_4.Services
{
    /// <summary>
    /// Внутренний шов Win32 RegisterHotKey / UnregisterHotKey для детерминированного модульного тестирования.
    /// </summary>
    internal interface IWin32HotkeyApi
    {
        bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        bool UnregisterHotKey(IntPtr hWnd, int id);

        int GetLastWin32Error();
    }

    /// <summary>
    /// Реализация глобальных системных горячих клавиш через Win32 RegisterHotKey и скрытое окно HWND_MESSAGE (HwndSource).
    /// Работает на UI-потоке WPF независимо от фокуса, минимизации или скрытия MainWindow в трей.
    /// </summary>
    public sealed class Win32GlobalHotkeyService : IGlobalHotkeyService
    {
        private const int WmHotkey = 0x0312;
        private static readonly IntPtr HwndMessage = new IntPtr(-3);

        private readonly IReadOnlyList<GlobalHotkeyBinding> _bindings;
        private readonly IErrorLogService _errorLog;
        private readonly IWin32HotkeyApi _api;
        private readonly Func<IntPtr> _externalHandleProvider;
        private readonly Dictionary<int, GlobalHotkeyBinding> _registeredById = new Dictionary<int, GlobalHotkeyBinding>();

        private HwndSource _hwndSource;
        private IntPtr _activeHandle = IntPtr.Zero;
        private bool _isEnabled;
        private bool _disposed;
        private GlobalHotkeyRegistrationResult _lastResult = GlobalHotkeyRegistrationResult.Disabled;

        public event EventHandler<GlobalHotkeyPressedEventArgs> HotkeyPressed;

        public Win32GlobalHotkeyService(IErrorLogService errorLog = null)
            : this(GlobalHotkeyBinding.DefaultBindings, errorLog, new NativeWin32HotkeyApi(), null)
        {
        }

        internal Win32GlobalHotkeyService(
            IReadOnlyList<GlobalHotkeyBinding> bindings,
            IErrorLogService errorLog = null,
            IWin32HotkeyApi api = null,
            Func<IntPtr> externalHandleProvider = null)
        {
            _bindings = bindings != null && bindings.Count > 0
                ? bindings.Where(b => b != null).ToList()
                : GlobalHotkeyBinding.DefaultBindings;
            _errorLog = errorLog;
            _api = api ?? new NativeWin32HotkeyApi();
            _externalHandleProvider = externalHandleProvider;
        }

        public bool IsEnabled => !_disposed && _isEnabled;

        public GlobalHotkeyRegistrationResult LastRegistrationResult => _lastResult;

        public GlobalHotkeyRegistrationResult SetEnabled(bool enabled)
        {
            if (_disposed)
                return GlobalHotkeyRegistrationResult.Disabled;

            if (!enabled)
            {
                UnregisterAll();
                _isEnabled = false;
                _lastResult = GlobalHotkeyRegistrationResult.Disabled;
                return _lastResult;
            }

            if (_isEnabled)
                return _lastResult;

            IntPtr handle = EnsureWindowHandle();
            if (handle == IntPtr.Zero)
            {
                _isEnabled = true;
                _lastResult = new GlobalHotkeyRegistrationResult(
                    isEnabled: true,
                    totalBindings: _bindings.Count,
                    registeredCount: 0,
                    failedBindings: _bindings);
                return _lastResult;
            }

            _activeHandle = handle;
            var failed = new List<GlobalHotkeyBinding>();
            var failedDescriptions = new List<string>();

            foreach (GlobalHotkeyBinding binding in _bindings)
            {
                if (_registeredById.ContainsKey(binding.Id))
                    continue;

                bool ok = _api.RegisterHotKey(_activeHandle, binding.Id, (uint)binding.Modifiers, binding.VirtualKey);
                if (ok)
                {
                    _registeredById[binding.Id] = binding;
                }
                else
                {
                    int win32Error = _api.GetLastWin32Error();
                    failed.Add(binding);
                    failedDescriptions.Add($"{binding.DisplayGesture} (Win32={win32Error})");
                }
            }

            _isEnabled = true;
            _lastResult = new GlobalHotkeyRegistrationResult(
                isEnabled: true,
                totalBindings: _bindings.Count,
                registeredCount: _registeredById.Count,
                failedBindings: failed);

            if (failedDescriptions.Count > 0)
            {
                _errorLog?.LogError(
                    "GlobalHotkeys",
                    $"Не удалось зарегистрировать часть глобальных горячих клавиш ({failedDescriptions.Count} из {_bindings.Count}): {string.Join(", ", failedDescriptions)}.");
            }

            return _lastResult;
        }

        internal bool ProcessHotkeyMessage(int hotkeyId)
        {
            if (_disposed || !_isEnabled)
                return false;

            if (!_registeredById.TryGetValue(hotkeyId, out GlobalHotkeyBinding binding))
                return false;

            HotkeyPressed?.Invoke(this, new GlobalHotkeyPressedEventArgs(binding));
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            UnregisterAll();
            _isEnabled = false;
            _lastResult = GlobalHotkeyRegistrationResult.Disabled;

            if (_hwndSource != null)
            {
                try
                {
                    _hwndSource.RemoveHook(WndProc);
                    _hwndSource.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    _hwndSource = null;
                }
            }

            _activeHandle = IntPtr.Zero;
        }

        private IntPtr EnsureWindowHandle()
        {
            if (_externalHandleProvider != null)
                return _externalHandleProvider();

            if (_hwndSource != null && !_hwndSource.IsDisposed && _hwndSource.Handle != IntPtr.Zero)
                return _hwndSource.Handle;

            try
            {
                var parameters = new HwndSourceParameters("SimpleWinampGlobalHotkeys")
                {
                    ParentWindow = HwndMessage,
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0
                };

                _hwndSource = new HwndSource(parameters);
                _hwndSource.AddHook(WndProc);
                return _hwndSource.Handle;
            }
            catch (Exception ex)
            {
                _errorLog?.LogError("GlobalHotkeys", "Не удалось создать скрытое окно сообщений для глобальных горячих клавиш.", ex);
                return IntPtr.Zero;
            }
        }

        private void UnregisterAll()
        {
            if (_registeredById.Count == 0)
                return;

            IntPtr handle = _activeHandle;
            if (handle != IntPtr.Zero)
            {
                foreach (int id in _registeredById.Keys.ToList())
                {
                    try
                    {
                        _api.UnregisterHotKey(handle, id);
                    }
                    catch
                    {
                    }
                }
            }

            _registeredById.Clear();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey && ProcessHotkeyMessage(wParam.ToInt32()))
                handled = true;

            return IntPtr.Zero;
        }

        private sealed class NativeWin32HotkeyApi : IWin32HotkeyApi
        {
            [DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool RegisterHotKeyExtern(IntPtr hWnd, int id, uint fsModifiers, uint vk);

            [DllImport("user32.dll", EntryPoint = "UnregisterHotKey", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool UnregisterHotKeyExtern(IntPtr hWnd, int id);

            public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk) =>
                RegisterHotKeyExtern(hWnd, id, fsModifiers, vk);

            public bool UnregisterHotKey(IntPtr hWnd, int id) =>
                UnregisterHotKeyExtern(hWnd, id);

            public int GetLastWin32Error() => Marshal.GetLastWin32Error();
        }
    }
}
