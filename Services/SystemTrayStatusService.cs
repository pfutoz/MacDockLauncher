using System;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using Forms = System.Windows.Forms;

namespace MacDockLauncher.Services;

public sealed record SystemTraySnapshot(
    string ClockText,
    string DateText,
    bool IsNetworkConnected,
    bool HasBattery,
    int BatteryPercent,
    bool IsCharging,
    string BatteryText);

/// <summary>
/// Windows のスタートメニュー・通知センター(Win+N)・クイック設定(Win+A)・隠れトレイ(Win+B)の呼び出しと、
/// 時計・日付・ネットワーク・バッテリー状態の取得を担当するサービスやで。
/// </summary>
public static class SystemTrayStatusService
{
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_SPACE = 0x20;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_A = 0x41;
    private const ushort VK_B = 0x42;
    private const ushort VK_N = 0x4E;
    private const ushort VK_S = 0x53;
    private const ushort VK_X = 0x58;

    public static SystemTraySnapshot GetSnapshot()
    {
        DateTime now = DateTime.Now;
        bool isOnline = false;
        try
        {
            isOnline = NetworkInterface.GetIsNetworkAvailable();
        }
        catch
        {
            // 無視
        }

        bool hasBattery = false;
        int batteryPercent = 100;
        bool isCharging = false;
        try
        {
            Forms.PowerStatus ps = Forms.SystemInformation.PowerStatus;
            hasBattery = (ps.BatteryChargeStatus & Forms.BatteryChargeStatus.NoSystemBattery) == 0 &&
                         ps.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown;
            if (hasBattery)
            {
                batteryPercent = Math.Clamp((int)Math.Round(ps.BatteryLifePercent * 100.0), 0, 100);
                isCharging = ps.PowerLineStatus == Forms.PowerLineStatus.Online ||
                             (ps.BatteryChargeStatus & Forms.BatteryChargeStatus.Charging) != 0;
            }
        }
        catch
        {
            // デスクトップPC等はバッテリーなし扱い
        }

        return new SystemTraySnapshot(
            ClockText: FormatClockText(now),
            DateText: FormatDateText(now),
            IsNetworkConnected: isOnline,
            HasBattery: hasBattery,
            BatteryPercent: batteryPercent,
            IsCharging: isCharging,
            BatteryText: FormatBatteryText(hasBattery, batteryPercent, isCharging));
    }

    public static string FormatClockText(DateTime dt) => dt.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string FormatDateText(DateTime dt)
    {
        string dow = dt.DayOfWeek switch
        {
            DayOfWeek.Sunday => "日",
            DayOfWeek.Monday => "月",
            DayOfWeek.Tuesday => "火",
            DayOfWeek.Wednesday => "水",
            DayOfWeek.Thursday => "木",
            DayOfWeek.Friday => "金",
            DayOfWeek.Saturday => "土",
            _ => string.Empty
        };
        return $"{dt.Month}/{dt.Day}({dow})";
    }

    public static string FormatBatteryText(bool hasBattery, int percent, bool isCharging)
    {
        if (!hasBattery)
        {
            return string.Empty;
        }

        int clamped = Math.Clamp(percent, 0, 100);
        return isCharging ? $"⚡{clamped}%" : $"🔋{clamped}%";
    }

    /// <summary>Windows 本物のスタートメニューを開きます（Win キー送信）。</summary>
    public static void OpenStartMenu() => SendSingleKey(VK_LWIN);

    /// <summary>Windows 本物のクイック設定（音量・Wi-Fi・Bluetooth 等）を開きます（Win + A）。</summary>
    public static void OpenQuickSettings() => SendWinCombo(VK_A);

    /// <summary>Windows 本物の通知センター＆カレンダーを開きます（Win + N）。</summary>
    public static void OpenNotificationCenter() => SendWinCombo(VK_N);

    /// <summary>Windows のクイックリンクメニューを開きます（Win + X）。</summary>
    public static void OpenPowerUserMenu() => SendWinCombo(VK_X);

    /// <summary>Windows 検索を開きます（Win + S）。</summary>
    public static void OpenWindowsSearch() => SendWinCombo(VK_S);

    /// <summary>Windows 本物の「隠れているインジケーター（オーバーフロー）」ポップアップを開きます。</summary>
    public static void FocusSystemTray()
    {
        _ = Task.Run(async () =>
        {
            if (TryInvokeTaskbarChevronViaUia())
            {
                return;
            }

            // フォールバック: Win+B でトレイへフォーカス → 110ms 後に Space でオーバーフロー展開
            SendWinCombo(VK_B);
            await Task.Delay(110).ConfigureAwait(false);
            SendSingleKey(VK_SPACE);
        });
    }

    private static bool TryInvokeTaskbarChevronViaUia()
    {
        try
        {
            AutomationElement? tray = AutomationElement.RootElement.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            if (tray is null)
            {
                return false;
            }

            AutomationElementCollection buttons = tray.FindAll(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

            foreach (AutomationElement btn in buttons)
            {
                string name = btn.Current.Name ?? string.Empty;
                string aid = btn.Current.AutomationId ?? string.Empty;
                bool isChevron =
                    name.Contains("隠れているインジケーター", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("非表示のアイコン", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Show Hidden Icons", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Notification Chevron", StringComparison.OrdinalIgnoreCase) ||
                    aid.Contains("Chevron", StringComparison.OrdinalIgnoreCase);

                if (!isChevron)
                {
                    continue;
                }

                if (btn.TryGetCurrentPattern(InvokePattern.Pattern, out object? invObj) && invObj is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }
                if (btn.TryGetCurrentPattern(TogglePattern.Pattern, out object? togObj) && togObj is TogglePattern tog)
                {
                    tog.Toggle();
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Info($"TryInvokeTaskbarChevronViaUia fallback: {ex.Message}");
        }

        return false;
    }

    /// <summary>PC をロックします。</summary>
    public static void LockPC() => LockWorkStation();

    private static void SendSingleKey(ushort vk)
    {
        var inputs = new INPUT[]
        {
            CreateKeyInput(vk, keyUp: false),
            CreateKeyInput(vk, keyUp: true)
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendWinCombo(ushort vk)
    {
        var inputs = new INPUT[]
        {
            CreateKeyInput(VK_LWIN, keyUp: false),
            CreateKeyInput(vk, keyUp: false),
            CreateKeyInput(vk, keyUp: true),
            CreateKeyInput(VK_LWIN, keyUp: true)
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT CreateKeyInput(ushort vk, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = keyUp ? KEYEVENTF_KEYUP : 0
            }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();
}
