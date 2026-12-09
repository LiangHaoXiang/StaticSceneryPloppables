// 放置工具。职责：把选中的克隆建筑交给游戏原版的「创建」管线去放，自己只负责激活和取消。
// 位置：由 SceneryPloppableUISystem.Select 激活；被取消时留下一个事件，由 UISystem 转给前端去关面板。
// 注意：只用 Create 模式（图章模式是 0.1.3 之前的旧方案，已弃用）；地皮、装饰等由原版创建管线按克隆的声明生成，
//   这里不需要、也不应该手动创建。
// 相关：SceneryPloppableUISystem.cs、Systems/GrowableVariantSystem.cs。

using Colossal.Logging;
using Game.Prefabs;
using Game.Tools;

namespace StaticSceneryPloppables.Tools
{
    /// <summary>
    /// 造景放置工具：把「剥离版建筑 prefab」经标准 Create 管线直接放置。
    ///
    /// 直接放置走引擎 Create 管线：ObjectInitializeSystem 按 prefab 声明登记地皮槽位，
    /// 随后 CreateAreas 建实体，归属/缓冲/清理全部由引擎维护，与迁移同源。
    /// </summary>
    public partial class SceneryPlacementTool : ObjectToolSystem
    {
        public static ILog log = LogManager.GetLogger($"{nameof(StaticSceneryPloppables)}.{nameof(SceneryPlacementTool)}")
            .SetShowsErrorsInUI(false);

        /// <summary>UI 轮询的待处理事件（"closePanel"）；由 UISystem 消费后清空。</summary>
        public static string PendingUIEvent = string.Empty;

        /// <summary>本工具是否仍处于「已激活且在放置」状态（UI 侧据此判断 Esc 是否已取消工具）。</summary>
        public bool IsPlacementActive => Enabled && m_ToolSystem != null && m_ToolSystem.activeTool == this;

        /// <summary>激活放置（直接放剥离建筑，Create 模式）。</summary>
        public void ActivateTool(BuildingPrefab buildingPrefab)
        {
            Enabled = true;
            if (buildingPrefab != null && TrySetPrefab(buildingPrefab))
            {
                base.mode = Mode.Create; // 标准创建管线（与 Find It / 原生放置一致）
                m_ToolSystem.activeTool = this;
                log.Warn($"[SSP] tool activated for {buildingPrefab.name} (Mode.Create)");
            }
            else
            {
                log.Warn($"[SSP] TrySetPrefab failed for {buildingPrefab?.name ?? "<null>"}");
                Enabled = false;
            }
        }

        public void DeactivateTool()
        {
            Enabled = false;
            if (m_ToolSystem != null && m_ToolSystem.activeTool == this)
            {
                m_ToolSystem.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            Enabled = false;
            log.Info("SceneryPlacementTool created");
        }
    }
}
