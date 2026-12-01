namespace BossMod.Shadowbringers.Alliance;

// 複製工廠廢墟首領之間的小怪：這段路沒有障礙物圖，場地跟著玩家走（同沒有模組時），不寫死邊界。
// 開打就啟用、不看玩家離主體多遠：全方位能量彈外圈到 48 碼，站遠的人也要看到。
public abstract class A10TrashModule(WorldState ws, Actor primary) : SimpleBossModule(ws, primary)
{
    protected override bool CheckPull() => PrimaryActor.IsTargetable && PrimaryActor.InCombat;
}
