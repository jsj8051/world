namespace World.Data;

/// <summary>地图的 18 类陆地柯本分区。分类依据是环境等级与雨季，存档中 0 代表水面。</summary>
public enum BiomeType : byte
{
    IceCap = 2,                // EF  冰原/极地冰盖
    Tundra = 3,                // ET  苔原

    TropicalRainforest = 14,   // Af  热带雨林
    TropicalMonsoon = 15,      // Am  热带季风林
    TropicalSavanna = 16,      // Aw  热带稀树草原

    HotDesert = 17,            // BWh 热带/亚热带沙漠
    ColdDesertKoppen = 18,     // BWk 冷沙漠
    HotSteppe = 19,            // BSh 热带半干旱草原
    ColdSteppe = 20,           // BSk 冷半干旱草原

    HumidSubtropical = 21,     // Cfa 湿润亚热带
    Oceanic = 22,              // Cfb 海洋性温带
    MonsoonSubtropical = 23,   // Cwa 冬干亚热带
    MediterraneanHot = 24,     // Csa 地中海（热夏）
    MediterraneanCool = 25,    // Csb 地中海（凉夏）

    ContinentalHot = 26,       // Dfa 湿润大陆（热夏）
    ContinentalWarm = 27,      // Dfb 湿润大陆（暖夏）
    Subarctic = 28,            // Dfc 亚寒带针叶林
    ContinentalDry = 29,       // Dwa 冬干大陆
}
