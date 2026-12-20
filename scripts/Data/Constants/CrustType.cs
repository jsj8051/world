namespace World.Data;

/// <summary>
/// 板块壳型（2 类，生成期按格数加权随机判定）。
/// <para>洋壳格由 ① 阶段铺海面高度，陆壳格铺陆面高度 ⇒ 陆地长在陆壳上；
/// 海岸线不由壳型直接决定——陆面基线穿过海面处才是岸。</para>
/// <para>顺序即默认值：0 = <see cref="Oceanic"/>，漏建 <c>CrustField</c> 时全为洋壳；
/// <c>PlateCrustOps.Build</c> 自身保证至少一个陆壳省（不会静默生成一个全是海的世界）。</para>
/// </summary>
public enum CrustType : byte
{
    Oceanic,
    Continental,
}
