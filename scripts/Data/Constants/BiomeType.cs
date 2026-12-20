namespace World.Data;

/// <summary>
/// 生物群系类型：只放柯本气候分类（Köppen–Geiger）的陆格气候型。
/// <para>编号即语义且曾按 byte 写入存档 ⇒ 永不重排、不回填已废编号（4–11、0/1/12/13/30/31 均为空缺）。</para>
/// <para>本枚举只覆盖陆格；需要海格 / 地形附加类时另立事实，不要回填此处。</para>
/// <para>B 组判据常数取 k = 10（沙漠 P &lt; 10·(T+14)，半干旱 10·(T+14) ≤ P &lt; 20·(T+14)）；
/// 按教科书的 20 改会让 BSh/BSk 恒产 0 格。</para>
/// </summary>
public enum BiomeType : byte
{
    IceCap = 2,                // EF  冰原/极地冰盖：最热月 < 0 °C
    Tundra = 3,                // ET  苔原：最热月 0~10 °C

    TropicalRainforest = 14,   // Af  热带雨林：最冷月 ≥18°C，最干月 ≥60mm
    TropicalMonsoon = 15,      // Am  热带季风林：最冷月 ≥18°C，干季短、年雨量支撑
    TropicalSavanna = 16,      // Aw  热带稀树草原：最冷月 ≥18°C，干季明显（冬干）

    HotDesert = 17,            // BWh 热带/亚热带沙漠：P < 10×(T+14)，年均 ≥18°C
    ColdDesertKoppen = 18,     // BWk 冷沙漠：P < 10×(T+14)，年均 <18°C
    HotSteppe = 19,            // BSh 热带半干旱草原：10×(T+14) ≤ P < 20×(T+14)，年均 ≥18°C
    ColdSteppe = 20,           // BSk 冷半干旱草原：同上，年均 <18°C

    HumidSubtropical = 21,     // Cfa 湿润亚热带：最冷月 >−3°C，最热月 ≥22°C，全年湿
    Oceanic = 22,              // Cfb 海洋性温带：最冷月 >−3°C，最热月 <22°C，全年湿
    MonsoonSubtropical = 23,   // Cwa 冬干亚热带：最冷月 >−3°C，最热月 ≥22°C，冬干
    MediterraneanHot = 24,     // Csa 地中海（热夏）：最冷月 >−3°C，最热月 ≥22°C，夏干
    MediterraneanCool = 25,    // Csb 地中海（凉夏）：最冷月 >−3°C，最热月 <22°C，夏干

    ContinentalHot = 26,       // Dfa 湿润大陆（热夏）：最冷月 ≤−3°C，最热月 ≥22°C
    ContinentalWarm = 27,      // Dfb 湿润大陆（暖夏）：最冷月 ≤−3°C，最热月 10~22°C
    Subarctic = 28,            // Dfc 亚寒带针叶林：最冷月 ≤−15°C，最热月 10~22°C
    ContinentalDry = 29,       // Dwa 冬干大陆：最冷月 ≤−3°C，冬干
}
