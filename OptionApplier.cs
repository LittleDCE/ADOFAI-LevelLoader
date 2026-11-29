using StArray.ModManager.Behaviours;

namespace LevelLoader;

/// <summary>
/// 持续保持「自动播放 / 不死」：
/// 游戏在重开、重载、切关卡时会自己重置 RDC.auto / GCS.useNoFail，
/// 所以不能只在加载后设一次，必须在你勾选期间持续保持。
/// </summary>
public sealed class OptionApplier : GameBehaviour
{
    public static long ApplyAtTicks;
    public static bool WantAuto;
    public static bool WantNoFail;

    private int _tick;

    public override void OnUpdate(float deltaTime)
    {
        if (!WantAuto && !WantNoFail) return;

        // 加载后立刻补一次
        if (ApplyAtTicks != 0 && DateTime.UtcNow.Ticks >= ApplyAtTicks)
        {
            ApplyAtTicks = 0;
            LevelLoaderMod.ApplyOptions(WantAuto, WantNoFail, true);
            return;
        }

        // 之后每约 0.5 秒核对一次（重载/重开会把状态清掉）
        if (++_tick < 30) return;
        _tick = 0;
        LevelLoaderMod.ApplyOptions(WantAuto, WantNoFail, false);
    }
}
