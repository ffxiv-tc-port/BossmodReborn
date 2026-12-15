using BossMod.Autorotation;
using Dalamud.Bindings.ImGui;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using Dalamud.Interface.Utility.Raii;

namespace BossMod;

public sealed class ConfigUI : IDisposable
{
    private class UINode(ConfigNode node)
    {
        public ConfigNode Node = node;
        public string Name = "";
        public int Order;
        public UINode? Parent;
        public List<UINode> Children = [];

        /// <summary>從根到本節點的名稱路徑（英文內部名），搜尋比對用。</summary>
        public List<string> Path = [];
    }

    private readonly List<UINode> _roots = [];
    private readonly UITree _tree = new();
    private readonly UITabs _tabs = new();
    private readonly AboutTab _about;
    private readonly ModuleViewer _mv;
    private readonly ConfigRoot _root;
    private readonly WorldState _ws;
    private readonly UIPresetDatabaseEditor? _presets;

    public ConfigUI(ConfigRoot config, WorldState ws, DirectoryInfo? replayDir, RotationDatabase? rotationDB)
    {
        _root = config;
        _ws = ws;
        _about = new(replayDir);
        _mv = new(rotationDB?.Plans, ws);
        _presets = rotationDB != null ? new(rotationDB) : null;

        _tabs.Add(Loc.T("Tab_Settings", "Settings"), DrawSettings);
        _tabs.Add(Loc.T("Tab_SupportedFights", "Supported bosses"), () => _mv.Draw(_tree, _ws));
        _tabs.Add(Loc.T("Tab_AutorotPresets", "Autorotation presets"), () => _presets?.Draw());
        _tabs.Add(Loc.T("Tab_SlashCommands", "Slash commands"), DrawAvailableCommands);
        _tabs.Add(Loc.T("Tab_About", "About"), _about.Draw);

        Dictionary<Type, UINode> nodes = [];
        var nodes2 = _root.Nodes;
        for (var i = 0; i < nodes2.Count; ++i)
        {
            var n = nodes2[i];
            nodes[n.GetType()] = new(n);
        }

        foreach (var (t, n) in nodes)
        {
            var props = t.GetCustomAttribute<ConfigDisplayAttribute>();
            n.Name = props?.Name ?? GenerateNodeName(t);
            n.Order = props?.Order ?? 0;
            n.Parent = props?.Parent != null ? nodes.GetValueOrDefault(props.Parent) : null;

            var parentNodes = n.Parent?.Children ?? _roots;
            parentNodes.Add(n);
        }

        SortByOrder(_roots);
        ResolvePaths(_roots, []);
    }

    public void Dispose()
    {
        _mv.Dispose();
    }

    public void ShowTab(string name) => _tabs.Select(name);

    public void Draw()
    {
        _tabs.Draw();
        AI.AIManager.Instance?.NoteState(AI.AIManager.SrcWindowConfig);
    }

    private static readonly (string, string)[] _availableAICommands =
    [
        ( "on", "Enables the AI." ),
        ( "off", "Disables the AI." ),
        ( "toggle", "Toggles the AI on/off." ),
        ( "targetmaster", "Toggles the focus on target leader." ),
        ( "follow slotX", "Follows the specified slot, eg. Slot1." ),
        ( "follow name", "Follows the specified party member by name." ),
        ( "ui", "Toggles the AI menu." ),
        ( "forbidactions", "Toggles the forbidding of actions. (only for autorotation)" ),
        ( "forbidactions on/off", "Sets forbid actions to on or off. (only for autorotation)" ),
        ( "forbidmovement", "Toggles the forbidding of movement." ),
        ( "forbidmovement on/off", "Sets forbid movement to on or off." ),
        ( "idlewhilemounted", "Toggles the idling while mounted." ),
        ( "idlewhilemounted on/off", "Sets idle while mounted to on or off." ),
        ( "followcombat", "Toggles following during combat." ),
        ( "followcombat on/off", "Sets following following during combat to on or off." ),
        ( "followmodule", "Toggles following during active boss module." ),
        ( "followmodule on/off", "Sets following following during active boss module to on or off." ),
        ( "followoutofcombat", "Toggles following during out of combat." ),
        ( "followoutofcombat on/off", "Sets following target out of combat to on or off." ),
        ( "followtarget", "Toggles following targets during combat." ),
        ( "followtarget on/off", "Sets following target during combat to on or off." ),
        ( "positional X", "Switch to positional when following targets. (any, rear, flank, front)" ),
        ( "maxdistancetarget X", "Sets max distance to target. (default = 2.6)" ),
        ( "maxdistanceslot X", "Sets max distance to slot. (default = 1)" ),
        ( "mindistance X", "Sets min distance to hitbox. (default = 0)" ),
        ( "prefdistance X", "Sets preferred distance to forbidden zones. (default = 0)" ),
        ( "movedelay X", "Sets AI movement decision delay. (default = 0)" ),
        ( "obstaclemaps", "Toggles loading obstacle maps." ),
        ( "obstaclemaps on/off", "Sets the loading of obstacle maps to on or off." ),
        ( "setpresetname X", "Sets an autorotation preset for the AI, eg. setpresetname vbm default." )
    ];

    private static readonly (string, string)[] _autorotationCommands =
    [
        ( "ar clear", "Clear current preset; autorotation will do nothing unless plan is active" ),
        ( "ar disable", "Force disable autorotation; no actions will be executed automatically even if plan is active." ),
        ( "ar set Preset", "Start executing specified preset." ),
        ( "ar toggle", "Force disable autorotation if not already; otherwise clear overrides." ),
        ( "ar toggle Preset", "Start executing specified preset unless it's already active; clear otherwise" ),
        ( "ar ui", "Toggle autorotation ui." ),
    ];

    private static readonly (string, string)[] _availableOtherCommands =
    [
        ( "restorerotation", "Toggle restore character orientation after action use setting." ),
        ( "resetcolors", "Resets all colors to their default values." ),
        ( "d", "Opens the debug menu." ),
        ( "r", "Opens the replay menu." ),
        ( "r on/off", "Starts/stops recording a replay." ),
        ( "gc", "Triggers the garbage collection." ),
        ( "radar", "toggles radar display" ),
        ( "radar on/off", "Sets radar display to on or off." ),
        ( "cfg", "Lists all configs." )
    ];

    private static void DrawAvailableCommands()
    {
        ImGui.Text(Loc.T("CFG_AvailableCommands", "Available Commands:"));
        ImGui.Separator();
        ImGui.Text(Loc.T("CFG_AI", "AI:"));
        ImGui.Separator();
        for (var i = 0; i < 28; ++i)
        {
            ref readonly var text = ref _availableAICommands[i];
            ImGui.Text($"/bmrai {text.Item1}: {Loc.T(text.Item2)}");
        }
        ImGui.Separator();
        ImGui.Text(Loc.T("CFG_AutorotCommands", "Autorotation commands:"));
        ImGui.Separator();
        for (var i = 0; i < 6; ++i)
        {
            ref readonly var text = ref _autorotationCommands[i];
            ImGui.Text($"/bmr {text.Item1}: {Loc.T(text.Item2)}");
        }
        ImGui.Separator();
        ImGui.Text(Loc.T("CFG_OtherCommands", "Other commands:"));
        ImGui.Separator();
        for (var i = 0; i < 9; ++i)
        {
            ref readonly var text = ref _availableOtherCommands[i];
            ImGui.Text($"/bmr {text.Item1}: {Loc.T(text.Item2)}");
        }
    }

    private string _searchText = "";
    private readonly List<List<string>> _filterNodes = [];

    private void DrawSettings()
    {
        ImGui.SetNextItemWidth(UiScale.Px(300));
        if (ImGui.InputTextWithHint("###configsearch", Loc.T("CFG_SearchHint", "Search for a setting..."), ref _searchText, 128))
            FilterNodes();

        ImGui.SameLine();
        using (ImRaii.Disabled(_searchText.Length == 0))
        {
            if (ImGui.Button(Loc.T("CFG_SearchClear", "Clear")))
            {
                _searchText = "";
                FilterNodes();
            }
        }

        using var child = ImRaii.Child("SettingsWindow", new Vector2(0, 0), true);
        if (child)
            DrawNodes(_roots);
    }

    private void ResolvePaths(List<UINode> nodes, IEnumerable<string> parent)
    {
        foreach (var n in nodes)
        {
            n.Path = [.. parent, n.Name];
            ResolvePaths(n.Children, n.Path);
        }
    }

    /// <summary>
    /// 比對一段文字是否命中搜尋詞。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>必須同時比對原文與譯文。</b>我們的設定頁標籤是在繪製當下才經
    /// <c>Loc.T</c> 翻成繁中的，資料結構裡存的仍是英文原文。只比英文的話，
    /// 使用者看著滿頁繁中、輸入繁中卻永遠零結果——搜尋框等於壞的。
    /// 反過來只比譯文則會讓缺譯的項目搜不到，所以兩邊都要比。
    /// </remarks>
    private bool TextMatches(string text)
        => text.Length > 0
        && (text.Contains(_searchText, StringComparison.InvariantCultureIgnoreCase)
            || Loc.T(text, text).Contains(_searchText, StringComparison.InvariantCultureIgnoreCase));

    private void FilterNodes()
    {
        _filterNodes.Clear();
        if (_searchText.Length == 0)
            return;

        foreach (var r in _roots)
            WalkNodes(r, [], _filterNodes);
    }

    /// <summary>
    /// 節點名的搜尋比對。除了 <see cref="TextMatches"/> 的原文／譯文兩軸，還要比對
    /// <see cref="NodeDisplayName"/> 的結果——職業節點顯示的是「舞者（DNC）」，
    /// 那個中文名不在 tw.json 的 <c>DNC</c> 鍵下（根本沒有那個鍵），
    /// 只比 <c>Loc.T(name, name)</c> 的話使用者搜「舞者」會永遠零結果。
    /// </summary>
    private bool NodeNameMatches(string name)
        => TextMatches(name)
        || NodeDisplayName(name).Contains(_searchText, StringComparison.InvariantCultureIgnoreCase);

    private void WalkNodes(UINode node, List<string> path, List<List<string>> results)
    {
        // 整頁命中：用 "*" 當萬用尾綴，代表這一頁底下所有項目都要顯示
        if (NodeNameMatches(node.Name))
        {
            results.Add([.. path, node.Name, "*"]);
            return;
        }

        foreach (var field in node.Node.GetType().GetFields())
        {
            var props = field.GetCustomAttribute<PropertyDisplayAttribute>();
            if (props != null && (TextMatches(props.Label) || TextMatches(props.Tooltip)))
                results.Add([.. path, node.Name, props.Label]);
        }

        path.Add(node.Name);
        foreach (var child in node.Children)
            WalkNodes(child, path, results);
        path.RemoveAt(path.Count - 1);
    }

    private bool MatchesFilter(List<string> path)
    {
        if (_filterNodes.Count == 0)
            return true;

        foreach (var filter in _filterNodes)
        {
            var i = 0;
            var ok = true;
            foreach (var f in filter)
            {
                if (f == "*" || i >= path.Count)
                    break;
                if (f != path[i])
                {
                    ok = false;
                    break;
                }
                ++i;
            }
            if (ok)
                return true;
        }
        return false;
    }

    // 欄位怎麼取值：值型別走型別化讀取委派（不裝箱）；Never＝其他非 Nullable 值型別，原本的型別分派一律不畫。
    private enum FieldKind { Object, Bool, Float, Int, Color, Enum, Never }

    // 一個設定欄位畫起來要用的反射結果；型別的欄位與屬性在執行期不變，所以每個型別只反射一次。
    // 契約：讀取委派以節點為參數、不抓任何節點實例 ⇒ 設定重載換成新實例也照樣讀到新值。
    private sealed record class FieldDisplay(FieldInfo Field, PropertyDisplayAttribute Props, PropertyComboAttribute? Combo, PropertySliderAttribute? Slider, GroupDetailsAttribute? Group, FieldInfo? DependsOn)
    {
        public readonly FieldKind Kind = KindOf(Field.FieldType);
        public readonly Delegate? Getter = BuildGetter(Field);
        public readonly Func<ConfigNode, bool>? DependsOnGetter = DependsOn?.FieldType == typeof(bool) ? (Func<ConfigNode, bool>?)BuildGetter(DependsOn) : null;

        // 列舉：同一個值重用同一個裝箱實例（值→裝箱只和列舉型別有關，與節點實例無關）
        private long _enumRaw;
        private Enum? _enumBox;

        public Enum ReadEnum(ConfigNode node)
        {
            var raw = ((Func<ConfigNode, long>)Getter!)(node);
            if (_enumBox == null || raw != _enumRaw)
            {
                _enumBox = (Enum)Field.GetValue(node)!;
                _enumRaw = raw;
            }
            return _enumBox;
        }

        public bool DependsOnEnabled(ConfigNode node) => DependsOnGetter != null ? DependsOnGetter(node) : DependsOn!.GetValue(node) is true;
    }

    private static FieldKind KindOf(Type t)
    {
        if (t == typeof(bool))
            return FieldKind.Bool;
        if (t == typeof(float))
            return FieldKind.Float;
        if (t == typeof(int))
            return FieldKind.Int;
        if (t == typeof(Color))
            return FieldKind.Color;
        if (t.IsEnum)
            return FieldKind.Enum;
        return t.IsValueType && Nullable.GetUnderlyingType(t) == null ? FieldKind.Never : FieldKind.Object;
    }

    // Bool/Float/Int/Color → Func<ConfigNode, 欄位型別>；Enum → Func<ConfigNode, long>（原始值）；Object → Func<ConfigNode, object?>。編不出來回 null＝退回反射。
    private static Delegate? BuildGetter(FieldInfo field)
    {
        var kind = KindOf(field.FieldType);
        if (kind == FieldKind.Never)
            return null;
        try
        {
            var p = Expression.Parameter(typeof(ConfigNode), "node");
            Expression body = Expression.Field(field.IsStatic ? null : Expression.Convert(p, field.DeclaringType!), field);
            var result = kind switch
            {
                FieldKind.Enum => typeof(long),
                FieldKind.Object => typeof(object),
                _ => field.FieldType
            };
            if (kind == FieldKind.Enum)
                body = Expression.Convert(Expression.Convert(body, Enum.GetUnderlyingType(field.FieldType)), typeof(long));
            else if (kind == FieldKind.Object)
                body = Expression.Convert(body, typeof(object));
            return Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(ConfigNode), result), body, p).Compile();
        }
        catch (Exception e)
        {
            Service.Log($"[ConfigUI] {field.DeclaringType?.Name}.{field.Name} 讀取委派建立失敗，改用反射：{e.Message}");
            return null;
        }
    }

    // 契約：只在繪製執行緒上讀寫。順序＝GetFields() 的順序、只留有 PropertyDisplay 的欄位。
    private static readonly Dictionary<Type, FieldDisplay[]> _fieldDisplays = [];

    private static FieldDisplay[] GetFieldDisplays(Type type)
    {
        if (!_fieldDisplays.TryGetValue(type, out var res))
        {
            List<FieldDisplay> list = [];
            foreach (var field in type.GetFields())
            {
                var props = field.GetCustomAttribute<PropertyDisplayAttribute>();
                if (props != null)
                {
                    var dep = field.GetCustomAttribute<PropertyDependsOnAttribute>() is { } d ? type.GetField(d.Field) : null;
                    list.Add(new(field, props, field.GetCustomAttribute<PropertyComboAttribute>(), field.GetCustomAttribute<PropertySliderAttribute>(), field.GetCustomAttribute<GroupDetailsAttribute>(), dep));
                }
            }
            _fieldDisplays[type] = res = [.. list];
        }
        return res;
    }

    public static void DrawNode(ConfigNode node, ConfigRoot root, UITree tree, WorldState ws, Func<PropertyDisplayAttribute, bool>? filter = null)
    {
        // draw page-wide preconditions/warnings *before* the options they apply to
        node.DrawHeader(tree, ws);

        // draw standard properties
        foreach (var fd in GetFieldDisplays(node.GetType()))
        {
            var props = fd.Props;
            if (filter != null && !filter(props))
                continue;

            bool changed;
            if (fd.DependsOn != null)
            {
                using var indent = ImRaii.PushIndent();
                using var disabled = ImRaii.Disabled(!fd.DependsOnEnabled(node));
                changed = DrawField(Loc.T(props.Label, props.Label), Loc.T(props.Tooltip, props.Tooltip), node, fd, root, tree, ws);
            }
            else
            {
                changed = DrawField(Loc.T(props.Label, props.Label), Loc.T(props.Tooltip, props.Tooltip), node, fd, root, tree, ws);
            }
            if (changed)
            {
                node.Modified.Fire();
            }

            if (props.Separator)
            {
                ImGui.Separator();
            }
        }

        // draw custom stuff
        node.DrawCustom(tree, ws);
    }

    private static string GenerateNodeName(Type t) => t.Name.EndsWith("Config", StringComparison.Ordinal) ? t.Name[..^"Config".Length] : t.Name;

    /// <summary>節點名（英文內部名）→ 職業列舉；只在名稱剛好等於某個 <see cref="Class"/> 成員時命中。</summary>
    private static readonly Dictionary<string, Class> _classNodeNames =
        Enum.GetValues<Class>().Where(c => c != Class.None).ToDictionary(c => c.ToString());

    /// <summary>
    /// 設定樹節點的顯示名稱。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>職業設定節點原本顯示的是三字母縮寫</b>——<see cref="GenerateNodeName"/> 由型別名
    /// （<c>DNCConfig</c>）產生節點名 <c>DNC</c>，而「技能調整」底下十一個職業節點都沒有指定
    /// <c>ConfigDisplay.Name</c>，於是整排都是 DNC／DRG／GNB…。對照官方繁中介面完全認不出來。
    /// 這裡把剛好等於 <see cref="Class"/> 成員的節點名，改用既有的 <c>CLASS_*</c> 譯名顯示，
    /// 縮寫保留在括號裡（縮寫是 BMR 各處通用的稱呼，拿掉反而不好對照）。
    /// <para>
    /// ⚠️ <b>只改顯示</b>：<c>UINode.Name</c>／<c>UINode.Path</c> 仍是英文內部名，
    /// 而設定檔的序列化鍵是<b>型別名</b>（<c>ConfigRoot.LoadFromFile</c> 走 <c>Type.GetType</c>），
    /// 兩者都不受影響。沒有 <c>CLASS_*</c> 譯文時（例如英文語系）退回原本的行為。
    /// </para>
    /// </remarks>
    private static string NodeDisplayName(string name)
    {
        if (_classNodeNames.TryGetValue(name, out var c))
        {
            var localized = Loc.T($"CLASS_{c}", "");
            if (localized.Length > 0)
                return $"{localized}（{name}）";
        }
        return Loc.T(name, name);
    }

    private static void SortByOrder(List<UINode> nodes)
    {
        nodes.Sort((a, b) => a.Order.CompareTo(b.Order));
        foreach (var n in nodes)
            SortByOrder(n.Children);
    }

    private void DrawNodes(List<UINode> nodes)
    {
        foreach (var n in _tree.Nodes(nodes.Where(n => MatchesFilter(n.Path)), n => new(NodeDisplayName(n.Name))))
        {
            // 沒有搜尋時 MatchesFilter 恆真：不傳過濾器，省掉每個欄位每幀組一份路徑
            DrawNode(n.Node, _root, _tree, _ws, _filterNodes.Count == 0 ? null : PathFilter(n.Path));
            DrawNodes(n.Children);
        }
    }

    private Func<PropertyDisplayAttribute, bool> PathFilter(List<string> path) => props => MatchesFilter([.. path, props.Label]);

    private static void DrawHelp(string tooltip)
    {
        // draw tooltip marker with proper alignment
        ImGui.AlignTextToFramePadding();
        if (tooltip.Length > 0)
        {
            UIMisc.HelpMarker(tooltip);
        }
        else
        {
            using var invisible = ImRaii.PushColor(ImGuiCol.Text, 0x00000000);
            UIMisc.IconText(Dalamud.Interface.FontAwesomeIcon.InfoCircle, "(?)");
        }
        ImGui.SameLine();
    }

    // 依讀取委派的型別分派；畫出來的控制項與 DrawProperty(object) 對同一個值的分派相同
    private static bool DrawField(string label, string tooltip, ConfigNode node, FieldDisplay fd, ConfigRoot root, UITree tree, WorldState ws) => fd.Getter switch
    {
        null => fd.Kind != FieldKind.Never && DrawProperty(label, tooltip, node, fd, fd.Field.GetValue(node), root, tree, ws),
        Func<ConfigNode, bool> get => DrawProperty(label, tooltip, node, fd.Field, fd.Combo, get(node)),
        Func<ConfigNode, float> get => DrawProperty(label, tooltip, node, fd.Field, fd.Slider, get(node)),
        Func<ConfigNode, int> get => DrawProperty(label, tooltip, node, fd.Field, fd.Slider, get(node)),
        Func<ConfigNode, Color> get => DrawProperty(label, tooltip, node, fd.Field, get(node)),
        Func<ConfigNode, long> => DrawProperty(label, tooltip, node, fd.Field, fd.ReadEnum(node)),
        Func<ConfigNode, object?> get => DrawProperty(label, tooltip, node, fd, get(node), root, tree, ws),
        _ => false
    };

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldDisplay fd, object? value, ConfigRoot root, UITree tree, WorldState ws) => value switch
    {
        bool v => DrawProperty(label, tooltip, node, fd.Field, fd.Combo, v),
        Enum v => DrawProperty(label, tooltip, node, fd.Field, v),
        float v => DrawProperty(label, tooltip, node, fd.Field, fd.Slider, v),
        int v => DrawProperty(label, tooltip, node, fd.Field, fd.Slider, v),
        string v => DrawProperty(label, tooltip, node, fd.Field, v),
        Color v => DrawProperty(label, tooltip, node, fd.Field, v),
        Color[] v => DrawProperty(label, tooltip, node, fd.Field, v),
        GroupAssignment v => DrawProperty(label, tooltip, node, fd.Field, fd.Group, v, root, tree, ws),
        _ => false
    };

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, PropertyComboAttribute? combo, bool v)
    {
        DrawHelp(tooltip);
        if (combo != null)
        {
            if (UICombo.Bool(label, combo.Values, ref v))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        else
        {
            if (ImGui.Checkbox(label, ref v))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, Enum v)
    {
        DrawHelp(tooltip);
        if (UICombo.Enum(label, ref v))
        {
            member.SetValue(node, v);
            return true;
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, PropertySliderAttribute? slider, float v)
    {
        DrawHelp(tooltip);
        if (slider != null)
        {
            var flags = ImGuiSliderFlags.None;
            if (slider.Logarithmic)
                flags |= ImGuiSliderFlags.Logarithmic;
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetWindowWidth() * 0.30f, 175));
            if (ImGui.DragFloat(label, ref v, slider.Speed, slider.Min, slider.Max, "%.3f", flags))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        else
        {
            if (ImGui.InputFloat(label, ref v))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, PropertySliderAttribute? slider, int v)
    {
        DrawHelp(tooltip);
        if (slider != null)
        {
            var flags = ImGuiSliderFlags.None;
            if (slider.Logarithmic)
                flags |= ImGuiSliderFlags.Logarithmic;
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetWindowWidth() * 0.30f, 175));
            if (ImGui.DragInt(label, ref v, slider.Speed, (int)slider.Min, (int)slider.Max, "%d", flags))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        else
        {
            if (ImGui.InputInt(label, ref v))
            {
                member.SetValue(node, v);
                return true;
            }
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, string v)
    {
        DrawHelp(tooltip);
        if (ImGui.InputText(label, ref v, 256))
        {
            member.SetValue(node, v);
            return true;
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, Color v)
    {
        DrawHelp(tooltip);
        var col = v.ToFloat4();
        if (ImGui.ColorEdit4(label, ref col, ImGuiColorEditFlags.PickerHueWheel))
        {
            member.SetValue(node, Color.FromFloat4(col));
            return true;
        }
        return false;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, Color[] v)
    {
        var modified = false;
        for (var i = 0; i < v.Length; ++i)
        {
            DrawHelp(tooltip);
            var col = v[i].ToFloat4();
            if (ImGui.ColorEdit4($"{label} {i}", ref col, ImGuiColorEditFlags.PickerHueWheel))
            {
                v[i] = Color.FromFloat4(col);
                member.SetValue(node, v);
                modified = true;
            }
        }
        return modified;
    }

    private static bool DrawProperty(string label, string tooltip, ConfigNode node, FieldInfo member, GroupDetailsAttribute? group, GroupAssignment v, ConfigRoot root, UITree tree, WorldState ws)
    {
        if (group == null)
            return false;

        DrawHelp(tooltip);
        var modified = false;
        foreach (var tn in tree.Node(label, false, v.Validate() ? Colors.TextColor1 : Colors.TextColor2, () => DrawPropertyContextMenu(node, member, v)))
        {
            using var indent = ImRaii.PushIndent();
            using var table = ImRaii.Table("table", group.Names.Length + 2, ImGuiTableFlags.SizingFixedFit);
            if (!table)
                continue;

            foreach (var n in group.Names)
                ImGui.TableSetupColumn(n);
            ImGui.TableSetupColumn("----");
            ImGui.TableSetupColumn(Loc.T("Name"));
            ImGui.TableHeadersRow();

            var assignments = root.Get<PartyRolesConfig>().SlotsPerAssignment(ws.Party);
            for (var i = 0; i < (int)PartyRolesConfig.Assignment.Unassigned; ++i)
            {
                var r = (PartyRolesConfig.Assignment)i;
                ImGui.TableNextRow();
                for (var c = 0; c < group.Names.Length; ++c)
                {
                    ImGui.TableNextColumn();
                    if (ImGui.RadioButton($"###{r}:{c}", v[r] == c))
                    {
                        v[r] = c;
                        modified = true;
                    }
                }
                ImGui.TableNextColumn();
                if (ImGui.RadioButton($"###{r}:---", v[r] < 0 || v[r] >= group.Names.Length))
                {
                    v[r] = -1;
                    modified = true;
                }

                var name = r.ToString();
                if (assignments.Length > 0)
                    name += $" ({ws.Party[assignments[i]]?.Name})";
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(name);
            }
        }
        return modified;
    }

    private static void DrawPropertyContextMenu(ConfigNode node, FieldInfo member, GroupAssignment v)
    {
        foreach (var preset in member.GetCustomAttributes<GroupPresetAttribute>())
        {
            if (ImGui.MenuItem(preset.Name))
            {
                for (var i = 0; i < preset.Preset.Length; ++i)
                    v.Assignments[i] = preset.Preset[i];
                node.Modified.Fire();
            }
        }
    }
}
