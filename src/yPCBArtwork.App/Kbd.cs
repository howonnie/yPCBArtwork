// yPCBArtwork - 실제 키보드 상태
//  잠금(Win+L / Ctrl+Alt+Del)·절전에서 돌아오면 창이 키를 뗀 메시지를 못 받아
//  Ctrl·Alt·Shift 가 계속 눌린 것으로 남을 수 있다 (Control.ModifierKeys 와 keyData 가 그 값을 씀).
//  그러면 G 가 Ctrl+Alt+G 로 들어와 단축키가 먹지 않으므로, 수정 키는 지금 실제로 눌렸는지 직접 읽는다.
using System.Runtime.InteropServices;

namespace YPcb.App;

static class Kbd
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern int GetMessageTime();
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr hwnd, uint min, uint max, uint remove);

    /// <summary>큐에 이미 쌓여 있는 같은 키의 눌림(반복) 메시지를 버림. 버린 개수를 돌려줌</summary>
    public static int DropQueuedRepeats(IntPtr hwnd, Keys key)
    {
        const uint WM_KEYDOWN = 0x0100, PM_REMOVE = 1, PM_NOREMOVE = 0;
        int n = 0;
        try
        {
            while (n < 200 && PeekMessage(out var m, hwnd, WM_KEYDOWN, WM_KEYDOWN, PM_NOREMOVE) && (int)m.wParam == (int)key)
            { PeekMessage(out _, hwnd, WM_KEYDOWN, WM_KEYDOWN, PM_REMOVE); n++; }
        }
        catch { }
        return n;
    }

    /// <summary>
    /// 길게 누를 때 쌓인 오래된 반복 입력인지: 반복(lParam 30번 비트)이면서 생긴 지 maxAgeMs 넘게 지난 것.
    /// 화면 그리기가 반복 속도보다 느리면 반복 입력이 밀려 쌓이므로 이런 것은 버림.
    /// </summary>
    public static bool IsRepeat(in Message m) => ((long)m.LParam & 0x40000000) != 0;

    public static bool StaleRepeat(in Message m, int maxAgeMs = 60)
    {
        try
        {
            bool repeat = ((long)m.LParam & 0x40000000) != 0;
            return repeat && unchecked(Environment.TickCount - GetMessageTime()) > maxAgeMs;
        }
        catch { return false; }
    }
    public static bool Down(Keys k) { try { return (GetAsyncKeyState((int)k) & 0x8000) != 0; } catch { return false; } }

    /// <summary>지금 실제로 눌린 Shift / Ctrl / Alt</summary>
    public static Keys Mods => (Down(Keys.ShiftKey) ? Keys.Shift : 0) | (Down(Keys.ControlKey) ? Keys.Control : 0) | (Down(Keys.Menu) ? Keys.Alt : 0);

    /// <summary>키 코드는 그대로, 수정 키는 실제 상태로 바꾼 keyData</summary>
    public static Keys Fix(Keys keyData) => (keyData & Keys.KeyCode) | Mods;
}
