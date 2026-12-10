// 模组入口。职责：注册三个系统（目录工厂、放置工具、界面桥）和信息卡，把界面词条注入游戏的本地化字典，并读入用户设置。
// 位置：游戏加载本模组时最先调用 OnLoad，之后的工作全部交给在这里注册的系统；OnDispose 只记一条日志。
// 注意：系统要注册在各自的更新相位上；当前语言没有对应词条时注册一份英文兜底，避免界面出现空白键名。
// 相关：Systems/GrowableVariantSystem.cs、SceneryPloppableUISystem.cs、Tools/SceneryPlacementTool.cs、
//   SspModInfoSection.cs、SspSettings.cs、Localization/LocaleSSP.cs、Localization/PrefabNamePatcher.cs。

using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace StaticSceneryPloppables
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger($"{nameof(StaticSceneryPloppables)}.{nameof(Mod)}")
            .SetShowsErrorsInUI(false);

        /// <summary>信息面板「用户创作内容」卡：原生 PdxMods 渲染器按此 ID 实时取卡片数据。</summary>
        public const string ModIdString = "167410";

        /// <summary>用户设置（单行 / 双行布局等）。OnLoad 时创建并读入已保存的值；读不了时保持默认值。</summary>
        public static SspSettings Settings { get; private set; }

        /// <summary>
        /// 详细诊断开关（默认关闭）：开启后构建期输出图标缺失统计与分段耗时，
        /// 且需配合 /p:SspDiagnostics=true 重新编译才含实体树 dump。
        /// 这些日志每轮都要拼字符串并写盘，会明显拖慢帧率；排查问题时临时改为 true 再编译。
        /// </summary>
        public static bool DiagnosticsEnabled = false;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                log.Info($"Current mod asset at {asset.path}");

            // 用户设置：由游戏负责保存到用户数据目录（StaticSceneryPloppables.coc，与存档无关）。
            // 放在注册系统之前——目录推给界面时会连带带上布局偏好，那时读入必须已经完成。
            // 第三个参数是「没有存档记录的字段用什么默认值」，Find It 也是另建一个默认实例传进去。
            SspSettings defaults = new SspSettings(this);
            Settings = new SspSettings(this);
            try
            {
                AssetDatabase.global.LoadSettings(nameof(StaticSceneryPloppables), Settings, defaults);
            }
            catch (System.Exception e)
            {
                // 设置文件损坏之类的问题不应该让整个模组加载失败：退回默认值
                log.Warn($"[SSP] settings load failed (using defaults): {e.GetType().Name} {e.Message}");
                Settings.SetDefaults();
            }

            log.Info($"[SSP] settings loaded: compactLayout={Settings.CompactLayout}");

            // 全量目录工厂 + 自有放置工具（ctrlC 同款注册相位）
            updateSystem.UpdateAt<Systems.GrowableVariantSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateAt<Tools.SceneryPlacementTool>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<SceneryPloppableUISystem>(SystemUpdatePhase.UIUpdate);

            // 信息面板「用户创作内容」卡：驱动 OnUpdate + 挂入原版中区 section 列表
            updateSystem.UpdateAt<SspModInfoSection>(SystemUpdatePhase.UIUpdate);
            updateSystem.World.GetOrCreateSystemManaged<Game.UI.InGame.SelectedInfoUISystem>()
                .AddMiddleSection(updateSystem.World.GetOrCreateSystemManaged<SspModInfoSection>());

            // 本地化：注册自己的词条（多语言），游戏切语言时字典随之切换
            try
            {
                var lm = GameManager.instance?.localizationManager;
                if (lm != null)
                {
                    // 建筑名（Assets.NAME[...]）的词条在语言切换时需要重新注入
                    Localization.PrefabNamePatcher.Attach(lm);

                    var langs = (Localization.LocaleSSP.Lang[])System.Enum.GetValues(typeof(Localization.LocaleSSP.Lang));
                    var known = new System.Collections.Generic.HashSet<string>();
                    foreach (var lang in langs)
                    {
                        var source = new Localization.LocaleSSP(lang);
                        foreach (var id in Localization.LocaleSSP.LocaleIds(lang))
                        {
                            if (TryAddSource(lm, id, source))
                            {
                                known.Add(id.ToLowerInvariant());
                            }
                        }
                    }

                    // 当前语言若不在覆盖范围内 → 注册英文兜底，避免出现空白 key
                    try
                    {
                        var active = lm.activeLocaleId;
                        if (!string.IsNullOrEmpty(active) && !known.Contains(active.ToLowerInvariant()))
                        {
                            TryAddSource(lm, active, new Localization.LocaleSSP(Localization.LocaleSSP.Lang.EN));
                            log.Warn($"locale {active} not covered, using English fallback");
                        }
                    }
                    catch (System.Exception e)
                    {
                        log.Warn($"locale fallback check failed: {e.Message}");
                    }
                }
            }
            catch (System.Exception e)
            {
                log.Warn($"locale registration failed: {e.Message}");
            }

        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
        }

        private static bool TryAddSource(Colossal.Localization.LocalizationManager lm, string localeId, Colossal.IDictionarySource source)
        {
            try
            {
                lm.AddSource(localeId, source);
                return true;
            }
            catch (System.Exception)
            {
                // 某些语言本就未安装，忽略
                return false;
            }
        }
    }
}
