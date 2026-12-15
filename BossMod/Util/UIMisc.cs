using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;

namespace BossMod;

public static class UIMisc
{
    public static bool Button(string label, float width, params (bool disabled, string reason)[] disabled)
    {
        var isDisabled = disabled.Any(d => d.disabled);
        using var disable = ImRaii.Disabled(isDisabled);
        var res = ImGui.Button(label, new(width, 0));
        if (isDisabled && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            // 還在上面的 ImRaii.Disabled 範圍內，不把 Alpha 推回 1 說明框會跟著變淡。
            using var tooltipAlpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 1f);
            using var tooltip = ImRaii.Tooltip();
            foreach (var d in disabled)
                if (d.disabled)
                    ImGui.TextUnformatted(d.reason);
        }
        return res;
    }
    public static bool Button(string label, bool disabled, string reason, float width = 0) => Button(label, width, (disabled, reason));

    // button that is disabled unless shift is held, useful for 'dangerous' operations like deletion
    public static bool DangerousButton(string label, float width = 0) => Button(label, !ImGui.IsKeyDown(ImGuiKey.ModShift), "Hold shift", width);

    public static void TextUnderlined(Vector4 colour, string text)
    {
        var size = ImGui.CalcTextSize(text);
        var cur = ImGui.GetCursorScreenPos();
        cur.Y += size.Y;
        ImGui.GetWindowDrawList().PathLineTo(cur);
        cur.X += size.X;
        ImGui.GetWindowDrawList().PathLineTo(cur);
        ImGui.GetWindowDrawList().PathStroke(ImGui.ColorConvertFloat4ToU32(colour));
        ImGui.TextColored(colour, text);
    }

    public static void Image(ISharedImmediateTexture? icon, Vector2 size)
    {
        var wrap = icon?.GetWrapOrDefault();
        if (wrap != null)
            ImGui.Image(wrap.Handle, size);
        else
            ImGui.Dummy(size);
    }

    public static bool ImageToggleButton(ISharedImmediateTexture? icon, Vector2 size, bool state, string text)
    {
        var cursor = ImGui.GetCursorPos();
        var padding = ImGui.GetStyle().FramePadding;
        ImGui.SetCursorPos(new(cursor.X + size.X + 2 * padding.X, cursor.Y + 0.5f * (size.Y - ImGui.GetFontSize())));
        ImGui.TextUnformatted(text);
        ImGui.SetCursorPos(cursor);

        var wrap = icon?.GetWrapOrDefault();
        if (wrap != null)
        {
            Vector4 tintColor = state ? new(1f, 1f, 1f, 1f) : new(0.5f, 0.5f, 0.5f, 0.85f);
            return ImGui.ImageButton(wrap.Handle, size, Vector2.Zero, Vector2.One, 1, Vector4.Zero, tintColor);
        }
        else
        {
            return ImGui.Button("", size);
        }
    }

    // 圖示字型共用一個 Font 實例：ImRaii.PushFont 每次 new 一個（說明圖示每個設定欄位每幀一次）。
    // Push／Pop 照樣維護 Dalamud 的字型推入計數（DefaultFont 讀它）；只在繪製執行緒用、不重入。
    private static readonly ImRaii.Font _iconFont = new();

    // works around issues with fonts in uidev
    public static unsafe bool IconButton(FontAwesomeIcon icon, string fallback, string text)
    {
        if (Service.PluginInterface == null)
            return ImGui.Button(fallback + text);
        _iconFont.Push(UiBuilder.IconFont);
        try
        {
            return ImGui.Button(icon.ToIconString() + text);
        }
        finally
        {
            _iconFont.Pop();
        }
    }

    public static unsafe void IconText(FontAwesomeIcon icon, string fallback)
    {
        if (Service.PluginInterface == null)
        {
            ImGui.TextUnformatted(fallback);
        }
        else
        {
            _iconFont.Push(UiBuilder.IconFont);
            try
            {
                ImGui.TextUnformatted(icon.ToIconString());
            }
            finally
            {
                _iconFont.Pop();
            }
        }
    }

    public static void HelpMarker(Func<string> helpText, FontAwesomeIcon icon = FontAwesomeIcon.InfoCircle)
    {
        IconText(icon, "(?)");
        if (ImGui.IsItemHovered())
        {
            using var tooltip = ImRaii.Tooltip();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35f);
            ImGui.TextUnformatted(helpText());
        }
    }
    // 與 HelpMarker(() => helpText, icon) 畫出相同的東西，但每次呼叫不配閉包與委派（設定頁每個選項每幀都呼叫）
    // 停用中的選項也要能看說明：hover 允許停用狀態，說明框不跟著變暗
    public static void HelpMarker(string helpText, FontAwesomeIcon icon = FontAwesomeIcon.InfoCircle)
    {
        IconText(icon, "(?)");
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 1f);
            using var tooltip = ImRaii.Tooltip();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35f);
            ImGui.TextUnformatted(helpText);
        }
    }
}
