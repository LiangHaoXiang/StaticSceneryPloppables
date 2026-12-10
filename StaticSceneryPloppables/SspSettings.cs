// 模组的用户设置（C# 侧）。职责：保存玩家在面板里改的偏好，由游戏负责存到用户本地数据。
// 位置：Mod.OnLoad 时创建并读入已保存的值；SceneryPloppableUISystem 通过触发绑定写入。
// 注意：值存在用户数据目录的 StaticSceneryPloppables.coc（与存档无关、所有城市通用），改完必须调 ApplyAndSave() 才会保存；
//   这里的默认值必须与界面的初始状态一致（界面以这里读出的值为准），否则开关会「反了」。
// 相关：Mod.cs、SceneryPloppableUISystem.cs、ssp-ui/src/mods/ssp-panel.tsx。

using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace StaticSceneryPloppables
{
    /// <summary>
    /// 本模组的用户设置。保存和读取都由游戏负责：用户数据目录下生成 StaticSceneryPloppables.coc，
    /// 与存档无关，下次进游戏自动读入（Find It、Move It 等模组的 .coc 文件是同一机制）。
    /// 所有设置项都对游戏的「选项 → 模组」页面隐藏：它们只在本模组的面板里调整。
    /// </summary>
    [FileLocation(nameof(StaticSceneryPloppables))]
    public sealed class SspSettings : ModSetting
    {
        public SspSettings(IMod mod) : base(mod)
        {
        }

        /// <summary>面板是否只显示一行建筑（单行布局）。默认 false，即两行。</summary>
        [SettingsUIHidden]
        public bool CompactLayout { get; set; }

        public override void SetDefaults()
        {
            CompactLayout = false;
        }
    }
}
