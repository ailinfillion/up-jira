using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UpJira.Widget;

// Modo escritorio: la ventana pasa a ser "propiedad" de Progman (la ventana del escritorio de Windows). Así queda
// fuera de la barra de tareas, sobrevive a Win+D / "Mostrar escritorio" (que trae el escritorio al frente junto con
// sus ventanas propias) y se manda al fondo del orden de ventanas cuando pierde el foco. No se usa SetParent sobre
// WorkerW (lo de los fondos animados) porque ahí la ventana deja de recibir bien el teclado.
// También registra el atajo global Ctrl+Alt+N, que trae la libreta al frente para escribir.
public sealed class DesktopHost : IDisposable
{
    private const int HotkeyId = 0x4E31;
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000;
    private const uint VkN = 0x4E;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private static readonly IntPtr HwndBottom = new(1);

    private readonly Window _window;
    private HwndSource? _source;

    public event Action? HotkeyPressed;
    public bool HotkeyRegistered { get; private set; }

    public DesktopHost(Window window) => _window = window;

    // Se llama en SourceInitialized (cuando ya existe el HWND).
    public void Attach()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source.AddHook(WndProc);
        HotkeyRegistered = RegisterHotKey(handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, VkN);
    }

    public void SetDesktopMode(bool desktop)
    {
        var helper = new WindowInteropHelper(_window);
        helper.Owner = desktop ? FindWindow("Progman", null) : IntPtr.Zero;
        if (desktop) SendToBack();
    }

    public void SendToBack()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        if (handle != IntPtr.Zero) SetWindowPos(handle, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is null) return;
        UnregisterHotKey(_source.Handle, HotkeyId);
        _source.RemoveHook(WndProc);
        _source = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
