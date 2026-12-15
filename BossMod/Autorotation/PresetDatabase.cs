using Dalamud.Utility;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace BossMod.Autorotation;

// note: presets in the database are immutable (otherwise eg. manager won't see the changes in active preset)
public sealed class PresetDatabase
{
    // 🔑 preset 名稱同一性的唯一比較器：preset 名是 IPC 端點的主鍵（跨外掛契約），查找（FindPresetByName）、UI 查重（CheckNameConflict）、
    //    IPC 的 Presets.Create/Delete 都必須用它，否則同一個名字在不同端點得到不一致的答案（Get 命中、Delete 卻不命中）。
    //    OrdinalIgnoreCase：大小寫不敏感、且不隨系統地區改變比對結果（CurrentCulture 會）；大小寫僅差的兩個 preset 只會命中先出現的那個。
    //    這裡不改變任何**存進去**的字串，只統一「查找/查重時算不算同一個」。
    public const StringComparison NameComparison = StringComparison.OrdinalIgnoreCase;

    // 📌 新預設的預設名稱。這是會被寫進資料庫、並被 FindPresetByName／深層迷宮設定以字串比對的
    //    **資料**，不是介面文字 —— 絕對不要包成 Loc.T，換語言會讓既有設定對不上而靜默失效。
    //    放在 PresetDatabase 而非 UIPresetEditor，是因為載入時的空名自動改名（NormalizeBlankUserPresetNames）
    //    與 UI 新增預設要沿用同一個常數，不能各寫各的。
    public const string DefaultPresetName = "New";

    private readonly AutorotationConfig _cfg = Service.Config.Get<AutorotationConfig>();

    public readonly List<Preset> DefaultPresets; // default presets, distributed as part of the plugin
    public readonly List<Preset> UserPresets; // user-defined presets, stored in user's preset db
    public Event<Preset?, Preset?> PresetModified = new(); // (old, new); old == null if preset is added, new == null if preset is removed

    private readonly FileInfo _dbPath;
    private readonly object _saveLock = new();
    private byte[]? _pendingSave;
    private bool _saveRunning;
    private Task? _saveTask;

    public List<Preset> AllPresets
    {
        get
        {
            var countD = DefaultPresets.Count;
            var countU = UserPresets.Count;
            List<Preset> presets = new(countD + countU);
            for (var i = 0; i < countD; ++i)
            {
                var def = DefaultPresets[i];
                if (def.HiddenByDefault == _cfg.HideDefaultPreset)
                {
                    presets.Add(def);
                }
            }
            for (var i = 0; i < countU; ++i)
            {
                presets.Add(UserPresets[i]);
            }
            return presets;
        }
    }

    public PresetDatabase(string rootPath, FileInfo defaultPresets)
    {
        _dbPath = new(rootPath + ".db.json");
        BackupUserPresetsOnce();
        DefaultPresets = LoadPresetsFromFile(defaultPresets, out _);
        UserPresets = LoadPresetsFromFile(_dbPath, out var loss);
        // 🔴 必須在任何 Save() 之前（含下面的空名改名）：存檔會把只讀進一部分的清單整份寫回
        if (loss != null)
            BackupAfterLoss(loss);
        // 🔴 在 BackupUserPresetsOnce 之後才動:改名會 Save() 覆寫 db，原檔已先備份成 .v1-backup.json。
        NormalizeBlankUserPresetNames();
    }

    /// <summary>
    /// 載入後把「名稱為空白」的既有使用者 preset 自動改成不重複的預設名並存回。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>只動空白名的那些</b>（<c>IsNullOrWhiteSpace</c>）——非空一律不碰。UI 端（CheckNameConflict）會擋新的空名，
    /// 但擋不了已經存下來的舊資料，所以在載入處收口。
    /// 空名會讓清單/下拉/深層迷宮設定的字串比對退化（見 <see cref="UIPresetEditor.CheckNameConflict"/> 註解）。
    /// <para>
    /// 改名沿用 UI 新增預設的同一個 <see cref="DefaultPresetName"/> 與 " (N)" 湊唯一規則，
    /// 唯一性用 <see cref="NameComparison"/> 對 DefaultPresets＋UserPresets 一起判（與 CheckNameConflict 一致）。
    /// </para>
    /// <para>
    /// 📌 冪等：改完 Save() 後檔內不再有空名，下次載入偵測不到、不會再動。
    /// </para>
    /// </remarks>
    private void NormalizeBlankUserPresetNames()
    {
        var renamed = 0;
        for (var i = 0; i < UserPresets.Count; ++i)
        {
            var p = UserPresets[i];
            if (!string.IsNullOrWhiteSpace(p.Name))
                continue;

            // 逐號湊唯一：base 名先套 DefaultPresetName，被占用就往上加 " (N)"。
            var newName = DefaultPresetName;
            var n = 1;
            while (NameTakenExcept(newName, i))
                newName = $"{DefaultPresetName} ({n++})";

            // 載入當下沒有任何 manager 持有這些物件（建構期），就地改 Name 是安全的。
            p.Name = newName;
            ++renamed;
            // 要使用者回報的診斷
            Service.Logger.Information($"[BMR] 偵測到空名循環預設，已自動改名為「{newName}」。");
        }
        if (renamed > 0)
            Save();
    }

    // 名字是否已被 DefaultPresets 或 UserPresets（排除 selfIndex 這一筆）占用 —— 與 CheckNameConflict 同語意、同比較器。
    private bool NameTakenExcept(string name, int selfIndex)
    {
        for (var i = 0; i < DefaultPresets.Count; ++i)
            if (string.Equals(DefaultPresets[i].Name, name, NameComparison))
                return true;
        for (var i = 0; i < UserPresets.Count; ++i)
            if (i != selfIndex && string.Equals(UserPresets[i].Name, name, NameComparison))
                return true;
        return false;
    }

    /// <summary>
    /// 第一次載入時，把使用者的 preset 資料庫逐位元組複製一份備份。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>為什麼需要</b>：策略軌的<b>序列化鍵</b>（track／option 的 InternalName）
    /// 一旦改變，舊存檔裡的字串就對不上，載入時 <c>FindIndex</c> 回 -1，
    /// 那一條設定<b>靜默消失</b>，而且存檔一被覆寫就再也救不回來。
    /// 循環框架改版必然會動到這些鍵，所以在任何載入發生之前先留一份原檔。
    /// <para>
    /// 📌 <b>只做一次</b>：備份檔已存在就不再覆寫 —— 否則第二次啟動會拿「已經失效的新檔」
    /// 蓋掉「還完好的舊備份」，那比沒有備份更糟。
    /// </para>
    /// <para>
    /// ⚠️ 逐位元組複製，不解析也不重新序列化：這份備份的用途是讓使用者手動還原，
    /// 經過我們的序列化器就不再是原檔了。
    /// </para>
    /// </remarks>
    private void BackupUserPresetsOnce()
    {
        try
        {
            if (!_dbPath.Exists)
                return;

            var backup = new FileInfo(Path.Combine(
                _dbPath.DirectoryName ?? "",
                Path.GetFileNameWithoutExtension(_dbPath.Name) + ".v1-backup.json"));
            if (backup.Exists)
                return;

            File.Copy(_dbPath.FullName, backup.FullName);
            // 要使用者回報的診斷
            Service.Logger.Information(
                $"[Autorotation] 循環預設資料庫已備份到 {backup.FullName}。" +
                "循環框架改版會讓舊的預設內容失效、需要重新建立；這份是改版前的原檔，只會產生一次。");
        }
        catch (Exception ex)
        {
            // 🔴 備份失敗不可以擋住外掛載入，但一定要說出來 —— 否則使用者會以為自己有備份
            Service.Logger.Information($"[Autorotation] 備份循環預設資料庫失敗（將繼續載入，但沒有備份）: {ex}");
        }
    }

    private void BackupAfterLoss(string loss)
    {
        var name = _dbPath.Name;
        var after = $"之後新增、修改、刪除或排序任何循環預設，都會用目前讀到的內容整份覆寫 {name}。";
        // 要使用者回報的診斷
        switch (UnreadableFileBackup.Backup(_dbPath.FullName, out var backup, out var error))
        {
            case UnreadableFileBackup.Result.Created:
                Service.Logger.Information($"[Autorotation] 循環預設資料庫{loss}，原檔已另存為 {backup}。{after}");
                break;
            case UnreadableFileBackup.Result.AlreadyBackedUp:
                Service.Logger.Information($"[Autorotation] 循環預設資料庫{loss}，相同內容先前已另存為 {backup}，這次不再另存。{after}");
                break;
            default:
                Service.Logger.Information($"[Autorotation] 循環預設資料庫{loss}，另存原檔失敗: {error}。之後存檔前會再試一次，另存不成就不覆寫 {name}。");
                break;
        }
    }

    // loss：檔在但沒有完整讀進來時的說明（有略過的預設／模組／設定、或整份無法解析）；完整讀到或檔不存在時為 null
    private List<Preset> LoadPresetsFromFile(FileInfo file, out string? loss)
    {
        loss = null;
        if (!file.Exists)
            return [];

        try
        {
            var data = PlanPresetConverter.PresetSchema.Load(file);
            using var json = data.document;
            // 逐筆反序列化：JsonPresetConverter.Read 對缺鍵/壞值會擲例外，整份一起反序列化時
            // 任何一筆壞 preset 會讓所有 preset 靜默消失 —— 壞的略過、好的保留。
            // BuildSerializationOptions 每次回新實例 ⇒ 計數用的轉換器只在這次載入、這個執行緒上
            var opts = Serialization.BuildSerializationOptions();
            var counts = new JsonPresetConverter.SkipCounter();
            opts.Converters.Add(new JsonPresetConverter(counts));
            List<Preset> res = [];
            var index = 0;
            var skipped = 0;
            var skippedModules = 0;
            var skippedSettings = 0;
            foreach (var jp in data.payload.EnumerateArray())
            {
                ++index;
                try
                {
                    counts.Modules = counts.Settings = 0;
                    var p = jp.Deserialize<Preset>(opts);
                    skippedModules += counts.Modules;
                    skippedSettings += counts.Settings;
                    if (p != null)
                        res.Add(p);
                }
                catch (Exception ex)
                {
                    var name = jp.ValueKind == JsonValueKind.Object && jp.TryGetProperty(nameof(Preset.Name), out var jn) ? jn.ToString() : $"第 {index} 筆";
                    // 要使用者回報的診斷
                    Service.Logger.Information($"[Autorotation] 循環預設「{name}」損毀，已略過（{file.Name} 裡其餘預設不受影響）: {ex.Message}");
                    ++skipped;
                }
            }
            List<string> parts = [];
            if (skipped > 0)
                parts.Add($"有 {skipped} 筆循環預設損毀");
            if (skippedModules > 0)
                parts.Add($"有 {skippedModules} 個模組找不到");
            if (skippedSettings > 0)
                parts.Add($"有 {skippedSettings} 項模組設定（軌道或選項）找不到");
            if (parts.Count > 0)
                loss = $" {file.Name} {string.Join("、", parts)}、已略過";
            return res;
        }
        catch (Exception ex)
        {
            Service.Logger.Information($"[Autorotation] 循環預設資料庫 '{file.FullName}' 無法解析，本次以空清單載入（原檔與備份未動）: {ex.Message}");
            loss = $" {file.Name} 無法解析、本次以空清單載入";
            return [];
        }
    }

    // if index >= 0: replace or delete
    // if index == -1: add (if replacement is non-null) or notify about reordering (otherwise)
    public void Modify(int index, Preset? replacement)
    {
        var previous = index >= 0 ? UserPresets[index] : null;

        if (index < 0 && replacement != null)
            UserPresets.Add(replacement);
        else if (index >= 0 && replacement == null)
            UserPresets.RemoveAt(index);
        else if (index >= 0 && replacement != null)
            UserPresets[index] = replacement;

        if (previous != null || replacement != null)
            PresetModified.Fire(previous, replacement);

        Save();
    }

    // 快照在呼叫端執行緒序列化（UserPresets 是主執行緒在改的裸 List）；寫檔在背景、同一時間只有一個，
    // 拖曳排序這種連續存檔只落最後一份快照。
    public void Save()
    {
        byte[] bytes;
        try
        {
            bytes = PlanPresetConverter.PresetSchema.Serialize(jwriter => JsonSerializer.Serialize(jwriter, UserPresets, Serialization.BuildSerializationOptions()));
        }
        catch (Exception ex)
        {
            LogSaveFailed(ex);
            return;
        }

        lock (_saveLock)
        {
            _pendingSave = bytes;
            if (_saveRunning)
                return;
            _saveRunning = true;
            _saveTask = Task.Run(DrainPendingSaves);
        }
    }

    // 不變式：_saveRunning 只在鎖內、確認沒有待寫快照時才清掉 ⇒ 不會有快照被留下沒人寫
    private void DrainPendingSaves()
    {
        while (true)
        {
            byte[]? bytes;
            lock (_saveLock)
            {
                bytes = _pendingSave;
                _pendingSave = null;
                if (bytes == null)
                {
                    _saveRunning = false;
                    return;
                }
            }

            try
            {
                UnreadableFileBackup.RequireBackup(_dbPath.FullName);
                FilesystemUtil.WriteAllBytesSafe(_dbPath.FullName, bytes);
                Service.Log($"Database saved successfully to '{_dbPath.FullName}'");
            }
            catch (Exception ex)
            {
                LogSaveFailed(ex);
            }
        }
    }

    // 不可擲例外：背景迴圈的 catch 裡擲出＝_saveRunning 永遠為真、之後的存檔全部不寫
    private void LogSaveFailed(Exception ex)
        => Service.Logger?.Warning($"[Autorotation] 循環預設資料庫 {_dbPath.Name} 存檔失敗，這次的改動沒有存進去，原檔仍是上一份完整內容。{ex.GetType().Name}: {ex.Message}");

    // 卸載時呼叫：等背景寫入把待寫快照寫完，最多 timeout；逾時記 Warning 後放棄。
    // 背景寫入只做檔案 I/O、不需要框架執行緒 ⇒ 在框架執行緒上等不會死鎖。
    public void FlushPendingSave(TimeSpan timeout)
    {
        var task = Volatile.Read(ref _saveTask);
        if (task == null || task.IsCompleted)
            return;
        try
        {
            if (task.Wait(timeout))
                return;
        }
        catch (Exception ex)
        {
            LogSaveFailed(ex);
            return;
        }
        Service.Logger?.Warning($"[Autorotation] 卸載時循環預設資料庫 {_dbPath.Name} 等了 {timeout.TotalSeconds:0.#} 秒還沒寫完，放棄等待；最後一次改動可能沒有存進去，原檔仍是上一份完整內容。");
    }

    public List<Preset> PresetsForClass(Class c)
    {
        var visible = AllPresets;
        var count = visible.Count;
        List<Preset> presets = new(count);
        for (var i = 0; i < count; ++i)
        {
            var vis = visible[i];
            var pm = vis.Modules;
            var countM = pm.Count;
            for (var j = 0; j < countM; ++j)
            {
                var pmj = pm[j];
                if (pmj.Definition.Classes[(int)c])
                {
                    presets.Add(vis);
                    break;
                }
            }
        }
        return presets;
    }

    public Preset? FindPresetByName(ReadOnlySpan<char> name, StringComparison cmp = NameComparison)
    {
        foreach (var p in AllPresets)
            if (name.Equals(p.Name, cmp))
                return p;
        return null;
    }
}
