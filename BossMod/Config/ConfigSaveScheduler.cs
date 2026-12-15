namespace BossMod;

// 設定存檔的去抖動與失敗重試。Request／Update／Flush 在主執行緒呼叫，存檔在背景跑、結果經 OnResult 回寫；狀態全在鎖內。
// 設定 UI 拖曳期間每一幀都會觸發 Modified ⇒ 只記最後一次改動的時間，安靜 Debounce 之後才寫一次，同一時間只跑一個存檔。
// 失敗（檔案被防毒或備份程式鎖住等）以 2／4／8 秒退避重試 MaxRetries 次；之後不再自動重試，但卸載沖出時仍會再寫一次。
public sealed class ConfigSaveScheduler(Func<bool> save)
{
    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1d);
    public const int MaxRetries = 3;

    private readonly object _lock = new();
    private DateTime _deadline = DateTime.MaxValue; // MaxValue＝沒有待寫入的改動
    private Task? _task;
    private int _failures;
    private bool _gaveUp;

    public void Request(DateTime now)
    {
        lock (_lock)
            _deadline = now + Debounce;
    }

    public void Update(DateTime now)
    {
        lock (_lock)
        {
            if (_deadline == DateTime.MaxValue || now < _deadline)
                return;
            if (_task is { IsCompleted: false })
                return; // 上一次存檔還沒寫完，下一幀再試，避免兩個寫入互搶檔案 handle
            _deadline = DateTime.MaxValue;
            _task = StartSave(now); // 退避從開始存檔的那一刻算，與 Update 同一個時鐘
        }
    }

    // 捕獲 now 的 lambda 獨立成方法：寫在 Update 裡，編譯器會在 Update 入口就配閉包＝每幀都配
    private Task StartSave(DateTime now) => Task.Run(() => OnResult(save(), now));

    public void OnResult(bool ok, DateTime now)
    {
        lock (_lock)
        {
            if (ok)
            {
                if (_failures > 0)
                    Service.Logger?.Information($"[Config] 設定存檔恢復正常（先前連續失敗 {_failures} 次）");
                _failures = 0;
                _gaveUp = false;
                return;
            }
            ++_failures;
            if (_failures <= MaxRetries)
            {
                if (_deadline == DateTime.MaxValue)
                    _deadline = now + TimeSpan.FromSeconds(1 << _failures);
            }
            else if (!_gaveUp)
            {
                _gaveUp = true;
                Service.Logger?.Warning($"[Config] 設定連續 {_failures} 次存檔失敗，不再自動重試；之後改設定或卸載時會再寫一次");
            }
        }
    }

    // 卸載／關遊戲時同步沖出：還沒寫的改動、以及最後一次失敗沒補上的都寫一次
    public void Flush(TimeSpan waitInflight)
    {
        Task? inflight;
        lock (_lock)
        {
            inflight = _task;
            _task = null;
        }
        try
        {
            inflight?.Wait(waitInflight);
        }
        catch (Exception e)
        {
            Service.Log($"Failed to wait for pending config save: {e}");
        }

        bool pending;
        lock (_lock)
        {
            pending = _deadline != DateTime.MaxValue || _failures > 0;
            _deadline = DateTime.MaxValue;
        }
        if (pending)
            OnResult(save(), DateTime.UtcNow);
    }
}
