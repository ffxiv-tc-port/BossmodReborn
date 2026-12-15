namespace BossMod.Stormblood.Extreme.Ex2Lakshmi;

// 列舉以外的敵方讀條由 Components.UnclaimedCastAOEs 照沒有模組時的猜法畫（改預設載入後不少掉原本通用雷達的覆蓋）。
class Ex2LakshmiStates : StateMachineBuilder
{
    public Ex2LakshmiStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<InnerDemonsGaze>()
            .ActivateOnEnter<InnerDemonsAOE>()
            .ActivateOnEnter<ThePallOfLight>()
            .ActivateOnEnter<DivineDenial>()
            .ActivateOnEnter<Components.UnclaimedCastAOEs>();
    }
}
