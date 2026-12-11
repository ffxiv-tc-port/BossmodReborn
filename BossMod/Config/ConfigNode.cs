using System.Text.Json;
using System.Text.Json.Serialization;
using System.Reflection;

namespace BossMod;

// attribute that specifies how config node should be shown in the UI
[AttributeUsage(AttributeTargets.Class)]
public sealed class ConfigDisplayAttribute : Attribute
{
    public string? Name { get; set; }
    public int Order { get; set; }
    public Type? Parent { get; set; }
}

// attribute that specifies how config node field or enumeration value is shown in the UI
[AttributeUsage(AttributeTargets.Field)]
public sealed class PropertyDisplayAttribute(string label, uint color = 0, string tooltip = "", bool separator = false) : Attribute
{
    public string Label { get; } = label;
    public uint Color { get; } = color == 0 ? Colors.TextColor1 : color;
    public string Tooltip { get; } = tooltip;
    public bool Separator { get; } = separator;
}

// 子設定：依附的 bool 欄位（同一個設定類別）關著時，這一項縮排並停用；說明圖示照樣可以 hover
[AttributeUsage(AttributeTargets.Field)]
public sealed class PropertyDependsOnAttribute(string field) : Attribute
{
    public string Field { get; } = field;
}

// attribute that specifies combobox should be used for displaying int/bool property
[AttributeUsage(AttributeTargets.Field)]
public sealed class PropertyComboAttribute(string[] values) : Attribute
{
    public string[] Values { get; } = values;

#pragma warning disable CA1019 // this is just a shorthand
    public PropertyComboAttribute(string falseText, string trueText) : this([falseText, trueText]) { }
#pragma warning restore CA1019
}

// attribute that specifies slider should be used for displaying float/int property
[AttributeUsage(AttributeTargets.Field)]
public sealed class PropertySliderAttribute(float min, float max) : Attribute
{
    public float Speed { get; set; } = 1;
    public float Min { get; } = min;
    public float Max { get; } = max;
    public bool Logarithmic { get; set; }
}

[AttributeUsage(AttributeTargets.Field)]
public sealed class PropertyStringOrderAttribute(string[] values) : Attribute
{
    public string[] Values { get; } = values;
}

// base class for configuration nodes
public abstract class ConfigNode
{
    // event fired when configuration node was modified; should be fired by anyone making any modifications
    // root subscribes to modification event to save updated configuration
    [JsonIgnore]
    public Event Modified = new();

    /// <summary>
    /// 畫在所有設定項<b>之前</b>的內容；預設什麼都不畫。
    /// </summary>
    /// <remarks>
    /// 存在的理由是 <see cref="DrawCustom"/> 在屬性迴圈<b>之後</b>才被呼叫，
    /// 只能把東西放在頁面底部。前置條件（「這一整頁的選項需要先滿足 X 才會動作」）
    /// 放在所有選項下面等於沒說 —— 使用者是先看到選項才捲到底的。
    /// <para>⚠️ 預設空實作，對沒有覆寫的設定節點零影響。</para>
    /// </remarks>
    public virtual void DrawHeader(UITree tree, WorldState ws) { }

    // draw custom contents; override this for complex config nodes
    public virtual void DrawCustom(UITree tree, WorldState ws) { }

    private static readonly ConcurrentDictionary<Type, FieldInfo[]> _fieldsCache = [];

    protected static FieldInfo[] GetSerializableFields(Type t)
    {
        if (_fieldsCache.TryGetValue(t, out var cachedFields))
            return cachedFields;

        var fields = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var len = fields.Length;
        var discoveredFields = new FieldInfo[len];
        var index = 0;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var field = ref fields[i];
            if (!field.IsStatic && !field.IsDefined(typeof(JsonIgnoreAttribute), false))
            {
                discoveredFields[index++] = field;
            }
        }

        return _fieldsCache[t] = discoveredFields[..index];
    }

    /// <summary>上一次 <see cref="Deserialize"/> 讀不懂而留原值的欄位（「欄位名: 原因」）；null＝全部讀進來。</summary>
    /// <remarks>刻意記錄而不拋出：覆寫 Deserialize 的節點在 base 之後的修正（陣列補長度、舊鍵換算）要照樣跑。</remarks>
    [JsonIgnore]
    internal List<string>? DeserializeFieldErrors;

    // deserialize fields from json; default implementation should work fine for most cases
    public virtual void Deserialize(JsonElement j, JsonSerializerOptions ser)
    {
        DeserializeFieldErrors = null;
        var type = GetType();
        foreach (var jfield in j.EnumerateObject())
        {
            var field = type.GetField(jfield.Name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null)
            {
                if (field.IsStatic)
                    continue;
                if (field.GetCustomAttribute<JsonIgnoreAttribute>() != null)
                    continue;

                // 逐欄隔離：一個欄位的值讀不懂只影響它自己，排在後面的欄位照常讀
                try
                {
                    var value = jfield.Value.Deserialize(field.FieldType, ser);
                    if (value != null)
                    {
                        field.SetValue(this, value);
                    }
                }
                catch (JsonException ex)
                {
                    (DeserializeFieldErrors ??= []).Add($"{jfield.Name}: {ex.Message}");
                }
            }
        }
    }

    // serialize node to json;
    public virtual void Serialize(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        var fields = GetSerializableFields(GetType());
        var len = fields.Length;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var field = ref fields[i];
            var fieldValue = field.GetValue(this);

            writer.WritePropertyName(field.Name);
            if (fieldValue is ConfigNode subNode)
            {
                subNode.Serialize(writer, options);
            }
            else
            {
                JsonSerializer.Serialize(writer, fieldValue, field.FieldType, options);
            }
        }

        writer.WriteEndObject();
    }
}

// utility to simplify listening for config modifications; callback is executed immediately for initial state
public sealed class ConfigListener<T>(T data, Action<T> modified) : IDisposable where T : ConfigNode
{
    public readonly T Data = data;
    private readonly EventSubscription _listener = data.Modified.ExecuteAndSubscribe(() => modified(data));

    public void Dispose() => _listener.Dispose();
}
