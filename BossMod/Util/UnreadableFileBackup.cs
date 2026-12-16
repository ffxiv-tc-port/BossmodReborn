using System.IO;

namespace BossMod;

// 讀壞（含部分略過）的檔在任何寫回之前留一份 <檔名>.bad-<時間>：逐位元組複製讀到的那份內容，
// CreateNew＝既有備份永不覆寫；同內容已有備份就不另存（存檔只在變動時發生，不改設定時每次載入都會走到這裡）。
// Backup 永不擲例外；log 由呼叫端寫（各自的等級與後果說明）。
// 另存失敗的檔記在 _owed：寫回前呼叫 RequireBackup 補一次，補不成就擲例外＝這次不寫。
public static class UnreadableFileBackup
{
    public enum Result { Created, AlreadyBackedUp, Failed }

    private static readonly HashSet<string> _owed = new(StringComparer.OrdinalIgnoreCase);

    public static void RequireBackup(string path)
    {
        lock (_owed)
            if (!_owed.Contains(path))
                return;
        // 原檔已經不在＝沒有東西會被蓋掉
        if (File.Exists(path) && Backup(path, out _, out var error) == Result.Failed)
            throw new IOException($"原檔沒有完整讀進來、也還沒能另存一份（{error}），所以不覆寫原檔");
        lock (_owed)
            _owed.Remove(path);
    }

    // 另存並組出「{head}＋結果」那一行；log 等級由呼叫端決定（呼叫端用 ?. 寫 log 時先存進變數，否則 Logger 為 null 會連另存都跳過）。
    // failWord：失敗句接在「另存原檔」之後的字（ConfigRoot 用「也」）。
    public static string BackupAndDescribe(string path, string name, string head, string after, string failWord = "")
        => Backup(path, out var backup, out var error) switch
        {
            Result.Created => $"{head}，原檔已另存為 {backup}。{after}",
            Result.AlreadyBackedUp => $"{head}，相同內容先前已另存為 {backup}，這次不再另存。{after}",
            _ => $"{head}，另存原檔{failWord}失敗: {error}。之後存檔前會再試一次，另存不成就不覆寫 {name}。",
        };

    public static Result Backup(string path, out string backupPath, out string error, DateTime? now = null)
    {
        backupPath = "";
        error = "";
        try
        {
            var original = File.ReadAllBytes(path);
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var name = Path.GetFileName(path);
            foreach (var old in new DirectoryInfo(dir).EnumerateFiles(name + ".bad-*"))
            {
                try
                {
                    if (old.Length == original.Length && File.ReadAllBytes(old.FullName).AsSpan().SequenceEqual(original))
                    {
                        backupPath = old.FullName;
                        return Result.AlreadyBackedUp;
                    }
                }
                catch (Exception)
                {
                    // 讀不到的舊備份不算「已備份過」，繼續比下一份
                }
            }

            backupPath = Path.Combine(dir, $"{name}.bad-{(now ?? DateTime.Now):yyyyMMdd-HHmmss-fff}");
            using (var fs = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.Write(original);
            return Result.Created;
        }
        catch (Exception e)
        {
            error = $"{e.GetType().Name}: {e.Message}";
            lock (_owed)
                _owed.Add(path);
            return Result.Failed;
        }
    }
}
