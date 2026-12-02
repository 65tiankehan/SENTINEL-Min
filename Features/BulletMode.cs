namespace SentinelMin.Features
{
    /// <summary>
    /// 子弹模式（只保留三档，2026-12-02 与产品对齐）。
    ///
    /// 取值和面板分段下标一一对应，`MinSettings.BulletMode` 直接按 int 落盘，
    /// 所以**不要**调整顺序或插值——插在中间会让老存档读成别的档。
    ///
    /// 语义照 SPT 免费版 SENTINEL 的口径（`BulletMode` / `SpecialBulletRuntime`）：
    ///   Normal    原版弹道，不附加任何效果。
    ///   Shockwave 命中点 7 米半径：18–70（按距离二次衰减）钝击伤害 + 刚体推离，
    ///             只作用于敌人，不伤自己与队友。
    ///   Vampiric  每发有效命中回复生命，上限 18/发，满血不触发。
    /// </summary>
    public enum BulletMode
    {
        Normal = 0,
        Shockwave = 1,
        Vampiric = 2,
    }
}
