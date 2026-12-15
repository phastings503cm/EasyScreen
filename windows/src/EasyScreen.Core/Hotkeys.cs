using System.Text.Json.Serialization;

namespace EasyScreen.Core;

/// <summary>Modifier flags; the values match RegisterHotKey's MOD_* constants.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
}

public enum HotkeyAction
{
    CaptureRegion,
    CaptureFullScreen,
    OpenSettings,
}

public static class HotkeyActions
{
    public static IReadOnlyList<HotkeyAction> All { get; } = Enum.GetValues<HotkeyAction>();

    public static string Title(this HotkeyAction action) => action switch
    {
        HotkeyAction.CaptureRegion => "Capture region",
        HotkeyAction.CaptureFullScreen => "Capture full screen",
        HotkeyAction.OpenSettings => "Open settings",
        _ => action.ToString(),
    };

    /// <summary>Stable key used in settings.json.</summary>
    public static string Key(this HotkeyAction action) => action switch
    {
        HotkeyAction.CaptureRegion => "captureRegion",
        HotkeyAction.CaptureFullScreen => "captureFullScreen",
        HotkeyAction.OpenSettings => "openSettings",
        _ => action.ToString(),
    };
}

/// <summary>A global keyboard shortcut: a Windows virtual-key code plus modifiers.</summary>
public readonly record struct HotkeyCombo(
    [property: JsonPropertyName("key")] int KeyCode,
    [property: JsonPropertyName("modifiers")] HotkeyModifiers Modifiers)
{
    public const int VkPrintScreen = 0x2C;
    public const int VkF1 = 0x70;
    public const int VkF24 = 0x87;

    /// <summary>Ctrl+Shift+1, the default "capture region" shortcut (the Mac uses ⇧⌘1).</summary>
    public static readonly HotkeyCombo DefaultRegion = new('1', HotkeyModifiers.Control | HotkeyModifiers.Shift);

    public bool IsFunctionKey => KeyCode >= VkF1 && KeyCode <= VkF24;
    public bool IsPrintScreen => KeyCode == VkPrintScreen;

    /// <summary>Has Ctrl, Alt or Win (Shift alone would swallow ordinary typing).</summary>
    public bool HasRequiredModifier => (Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0;

    public bool IsValidGlobalHotkey => KeyCode != 0 && !IsModifierKey(KeyCode) && (HasRequiredModifier || IsFunctionKey || IsPrintScreen);

    public string DisplayString
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            parts.Add(KeyName(KeyCode));
            return string.Join("+", parts);
        }
    }

    public override string ToString() => DisplayString;

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static string KeyName(int vk)
    {
        if (vk is >= '0' and <= '9' or >= 'A' and <= 'Z') return ((char)vk).ToString();
        if (vk >= VkF1 && vk <= VkF24) return $"F{vk - VkF1 + 1}";
        if (vk is >= 0x60 and <= 0x69) return $"Num {vk - 0x60}";
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            VkPrintScreen => "Print Screen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => $"Key {vk}",
        };
    }
}
