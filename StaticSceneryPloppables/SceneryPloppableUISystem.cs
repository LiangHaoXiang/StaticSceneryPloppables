// C# 与前端之间的桥。职责：把目录一次性推给面板，并把前端的「选条目 / 退工具 / 查图标 / 切布局」转成 C# 动作。
// 位置：上游读 GrowableVariantSystem 的目录，下游驱动 Tools/SceneryPlacementTool；每帧 OnUpdate 监听工具的启用与取消。
// 注意：Esc 是「先退工具、第二次再关面板」的两段式，靠这里的抑制位实现，别改成「工具一停就关面板」；
//   目录建完就不再变，之后不再推送；搜索和筛选全在前端完成，不要在这里新加查询接口。
// 相关：Systems/GrowableVariantSystem.cs、Tools/SceneryPlacementTool.cs、ssp-ui/src/mods/ssp-panel.tsx、
//   ssp-ui/src/mods/optional-ail-icons.ts。

using System;
using System.Text;
using Colossal.UI.Binding;
using Game;
using Game.SceneFlow;
using Game.UI;
using StaticSceneryPloppables.Systems;
using StaticSceneryPloppables.Tools;

namespace StaticSceneryPloppables
{
    /// <summary>
    /// Gameface 桥：**推送整份目录**（ssp.catalog：构建期间面板开着时每新增一批推一次阶段性目录，建完推最终版，之后不再推）
    /// + 选择放置（ssp.select）+ 工具取消事件（ssp.uievent）
    /// + 按需图标查询（ssp.requestOptionalIcon → ssp.optionalIconResult，仅当前可见窗口条目；配合可选的 Asset Icon Library）
    /// + 放置工具激活状态（ssp.toolActive，Esc 两段式第一段的判断依据）。
    /// 目录建完后不再变；搜索/筛选/排序全部在前端完成——打字不触发任何 C# 计算。
    /// 绑定协议：GetterValueBinding 推送事件名为 &lt;name&gt;.update，JS 需先 trigger &lt;name&gt;.subscribe。
    /// 注意：界面订阅时发回的是绑定**缓存的值**，只有上次 Update() 时没有订阅者才会重新取值；
    /// C# 里的值变了必须调用 Update() 才会推送并刷新缓存，否则界面重开面板时拿到的还是旧值（布局开关踩过）。
    /// </summary>
    public partial class SceneryPloppableUISystem : UISystemBase
    {
        private GetterValueBinding<string> m_CatalogBinding;
        private GetterValueBinding<string> m_EventBinding;
        private GetterValueBinding<string> m_OptionalIconBinding;
        private GetterValueBinding<bool> m_ToolActiveBinding;
        private string m_OptionalIconResult = string.Empty;
        private bool m_CatalogPushed;
        private int m_BuildVersionPushed;
        private string m_PushedEvent = string.Empty;
        private bool m_PanelVisible;
        private SceneryPlacementTool m_Tool;
        private bool m_ToolWasActive;
        private bool m_SuppressClosePanel;

        protected override void OnCreate()
        {
            base.OnCreate();
#if SSP_DIAG
            InitDiagnostics();
#endif

            m_CatalogBinding = new GetterValueBinding<string>("ssp", "catalog", BuildCatalogJson);
            AddBinding(m_CatalogBinding);
            m_EventBinding = new GetterValueBinding<string>("ssp", "uievent", () => Tools.SceneryPlacementTool.PendingUIEvent);
            AddBinding(m_EventBinding);
            // 注：语言由游戏本地化字典提供（LocaleSSP + AddSource），筛选/排序由前端完成，
            // 因此不再需要 ssp.lang / ssp.setFilter / ssp.search / ssp.resetOffset。
            AddBinding(new TriggerBinding<int>("ssp", "select", Select));
            // 仅按面板当前窗口索引，重读原版源建筑已被 AIL 写入的图标；无 AIL 不产生强依赖。
            m_OptionalIconBinding = new GetterValueBinding<string>("ssp", "optionalIconResult", () => m_OptionalIconResult);
            AddBinding(m_OptionalIconBinding);
            AddBinding(new TriggerBinding<string>("ssp", "requestOptionalIcon", RequestOptionalIcon));
            // 面板挂载/卸载上报：面板关闭时不再推送 uievent（否则 UI 侧没有 handler，会刷 WARN）
            AddBinding(new TriggerBinding<bool>("ssp", "panelVisible", visible =>
            {
                // 面板重新打开：把「每种建筑已放置多少」标为待重算，定位按钮才不会按旧数据显示
                if (visible && !m_PanelVisible)
                {
                    m_PlacedDirty = true;
                }

                m_PanelVisible = visible;
            }));
            // 面板布局切换（单行 / 双行）：写入用户设置并立即保存，下次进游戏保持
            AddBinding(new TriggerBinding<bool>("ssp", "setCompactLayout", SetCompactLayout));
            // 放置工具激活状态（Esc 两段式第一段的判断依据）：前端 Back 据此决定先退工具还是关面板
            m_ToolActiveBinding = new GetterValueBinding<bool>("ssp", "toolActive", () => m_Tool != null && m_Tool.IsPlacementActive);
            AddBinding(m_ToolActiveBinding);
            AddBinding(new TriggerBinding("ssp", "closeTool", () =>
            {
                var tool = World.GetExistingSystemManaged<SceneryPlacementTool>();
                // 前端主动取消（Esc 第一段）：抑制随之而来的 closePanel 推送，面板保持打开；
                // 仅在工具确实激活时置位，避免残留标志吞掉之后切换工具时的关面板事件
                if (tool != null && tool.IsPlacementActive)
                {
                    m_SuppressClosePanel = true;
                }
                tool?.DeactivateTool();
            }));
            InitLocate();
        }

        protected override void OnUpdate()
        {
            // 目录还在构建、面板又开着：目录每新增一批就推一次阶段性目录，面板上的「已 N 条」才会往前走。
            // 面板没开时不推（没有订阅者）；之后打开时这里会补推，首次打开则由订阅直接取到当前值
            if (!GrowableVariantSystem.BuildComplete && m_PanelVisible
                && GrowableVariantSystem.BuildVersion != m_BuildVersionPushed)
            {
                m_BuildVersionPushed = GrowableVariantSystem.BuildVersion;
                m_CatalogBinding.Update();
            }

            // 目录构建完成 → 推送最终版（此前前端订阅会拿到 complete=false 并自行重试）
            if (!m_CatalogPushed && GrowableVariantSystem.BuildComplete)
            {
                m_CatalogPushed = true;
                m_CatalogBinding.Update();
                Mod.log.Warn($"[SSP] catalog pushed to UI: {GrowableVariantSystem.Catalog.Count} entries");
            }

            // 放置工具被取消后的处理，见下。注意：放置时右键是「旋转建筑」而不是取消——原版 ObjectToolSystem
            // 在创建模式下把副键改绑成 Rotate Object，并关掉了鼠标取消（1.7.0 源码）；退出放置靠 Esc 或切到别的工具
            if (m_Tool == null)
            {
                m_Tool = World.GetExistingSystemManaged<SceneryPlacementTool>();
            }

            bool toolActive = m_Tool != null && m_Tool.IsPlacementActive;
            if (m_ToolWasActive && !toolActive)
            {
                m_Tool?.DeactivateTool();
                if (m_SuppressClosePanel)
                {
                    // Esc 第一段（前端主动取消）：只退工具不关面板
                    m_SuppressClosePanel = false;
                }
                else
                {
                    // 切到别的工具等被动停用（不是 Esc 第一段）→ 关面板
                    Tools.SceneryPlacementTool.PendingUIEvent = "closePanel";
                }
            }

            m_ToolWasActive = toolActive;
            UpdatePlaced();
            m_ToolActiveBinding.Update();

            // C# 侧事件 → 推给 UI（面板据此关闭）
            // 只在「有事件 且 面板可见」时推送：空字符串也会触发一次 Update，面板已关闭时就是
            // Player.log 里那条 "ssp.uievent.update ... no handler" 告警的来源。
            string pending = Tools.SceneryPlacementTool.PendingUIEvent;
            if (pending.Length == 0)
            {
                m_PushedEvent = string.Empty; // 事件已消费，允许下次同类事件再次触发
            }
            else if (!m_PanelVisible)
            {
                // 面板已关闭：没有订阅者，直接丢弃
                Tools.SceneryPlacementTool.PendingUIEvent = string.Empty;
                m_PushedEvent = string.Empty;
            }
            else if (pending != m_PushedEvent)
            {
                m_PushedEvent = pending;
                Tools.SceneryPlacementTool.PendingUIEvent = string.Empty;
                m_EventBinding.Update();
            }
            else
            {
                Tools.SceneryPlacementTool.PendingUIEvent = string.Empty;
            }

#if SSP_DIAG
            if (Mod.DiagnosticsEnabled)
            {
                DumpObjectTrees(); // 诊断：实体树 dump，默认关闭
            }
#endif
        }

        /// <summary>
        /// 响应前端的图标查询（请求格式 "目录下标:流水号"，回应原样带回两者并附上图标地址）。
        /// 返回源建筑当前可用的图标地址；空地址表示没有可用图标，由前端保留分区图。
        /// 优先级：
        ///   ① 装了 Asset Icon Library 且它已替换了该建筑的图标（coui://ail/ 开头）→ 用它；
        ///   ② 标志性建筑和服务建筑 → 用原版图标（这两类在游戏自带图集里有图，不需要任何其他模组）；
        ///   ③ 其余常规分区建筑 → 没装 AIL 就返回空，前端显示分区图。
        /// </summary>
        private void RequestOptionalIcon(string request)
        {
            if (string.IsNullOrEmpty(request)) return;
            int separator = request.IndexOf(':');
            if (separator <= 0 || separator >= request.Length - 1
                || !int.TryParse(request.Substring(0, separator), out int index)
                || !int.TryParse(request.Substring(separator + 1), out int serial))
            {
                return;
            }

            var catalog = GrowableVariantSystem.Catalog;
            if (!m_PanelVisible || !GrowableVariantSystem.BuildComplete || index < 0 || index >= catalog.Count)
            {
                return;
            }

            string uri = string.Empty;
            try
            {
                var entry = catalog[index];
                var source = entry.Source;
                if (source != null)
                {
                    string current = ImageSystem.GetIcon(source);
                    if (current != null && current.StartsWith("coui://ail/", StringComparison.OrdinalIgnoreCase))
                    {
                        uri = current;
                    }
                    else if (entry.IsSignature || entry.IsService)
                    {
                        // 标志楼/服务建筑免 AIL：原版图集实测有图，内置图标或 thumbnail:// 都实际可渲染
                        uri = !string.IsNullOrEmpty(current)
                            ? current
                            : source.thumbnailUrl + "?width=128&height=128";
                    }
                }
            }
            catch (Exception)
            {
                // 插件不存在、prefab 已失效或图标正在更新时维持分区图；不要让 UI 查询打断游戏。
            }

            m_OptionalIconResult = "{\"i\":" + index + ",\"s\":" + serial
                + ",\"url\":\"" + GrowableVariantSystem.JsonEscape(uri) + "\"}";
            m_OptionalIconBinding.Update();
        }

        private void Select(int index)
        {
            var catalog = GrowableVariantSystem.Catalog;
            if (index < 0 || index >= catalog.Count)
            {
                return;
            }

            if (catalog[index].Building != null)
            {
                World.GetOrCreateSystemManaged<SceneryPlacementTool>().ActivateTool(catalog[index].Building);
            }
        }

        /// <summary>
        /// 响应面板的单行 / 双行切换：写入用户设置并立即保存（游戏负责落到用户数据目录的
        /// StaticSceneryPloppables.coc，与存档无关）。当前值随目录 JSON 一起带给界面，见 BuildCatalogJson。
        /// </summary>
        private void SetCompactLayout(bool compact)
        {
            SspSettings settings = Mod.Settings;
            if (settings == null || settings.CompactLayout == compact)
            {
                return;
            }

            settings.CompactLayout = compact;
            try
            {
                settings.ApplyAndSave();
            }
            catch (Exception e)
            {
                // ApplyAndSave 是 async void：这里只接得到同步抛出的异常，之后的保存失败只会出现在游戏日志里
                Mod.log.Warn($"[SSP] save panel layout failed: {e.GetType().Name} {e.Message}");
            }

            Mod.log.Info($"[SSP] panel layout set to {(compact ? "1" : "2")} row(s), saved");
        }

        /// <summary>整份目录序列化（界面每次订阅时求值；字段已在构建期转义）。</summary>
        private string BuildCatalogJson()
        {
            var catalog = GrowableVariantSystem.Catalog;
            var sb = new StringBuilder(256 * 1024);
            sb.Append("{\"total\":").Append(catalog.Count)
              .Append(",\"complete\":").Append(GrowableVariantSystem.BuildComplete ? "true" : "false")
              // 布局偏好随目录一起带给界面：界面拿到目录时它已经就绪，面板不会先高后矮地跳一下
              .Append(",\"compact\":").Append(Mod.Settings != null && Mod.Settings.CompactLayout ? "true" : "false")
              .Append(",\"items\":[");

            for (int i = 0; i < catalog.Count; i++)
            {
                var e = catalog[i];
                if (i > 0)
                {
                    sb.Append(',');
                }

                sb.Append("{\"i\":").Append(i)
                  .Append(",\"n\":\"").Append(e.NameJson).Append('"')
                  .Append(",\"rn\":\"").Append(e.RawNameJson).Append('"')
                  .Append(",\"si\":").Append(e.NameHasInfo ? "false" : "true")
                  .Append(",\"z\":\"").Append(e.Zone).Append('"')
                  .Append(",\"mx\":").Append(e.IsMixed ? "true" : "false")
                  .Append(",\"st\":\"").Append(e.Style).Append('"')
                  .Append(",\"d\":\"").Append(e.Density).Append('"')
                  .Append(",\"l\":").Append(e.Level)
                  .Append(",\"w\":").Append(e.LotW)
                  .Append(",\"dp\":").Append(e.LotD)
                  .Append('}');
            }

            sb.Append("]}");
            return sb.ToString();
        }
    }
}
