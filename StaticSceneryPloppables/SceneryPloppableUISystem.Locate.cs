// 定位已放置的建筑（C# 侧）。职责：统计目录里每种建筑在地图上已放置了多少（决定界面上的定位按钮显不显示），
//   并在界面点击「定位」时把镜头和选中切到下一个该类建筑。
// 位置：SceneryPloppableUISystem 的一部分——初始化和每帧更新由主文件调用；界面通过 ssp.placed / ssp.locate 通信。
// 注意：统计只用来决定按钮显不显示，可能过时；真正定位时一律现场重查，不认统计里的实体（可能已拆除）。
//   统计要遍历全部已放置的建筑，所以只在面板打开时做：打开时、之后每分钟一次（Find It 同款），
//   另外一有建筑被放下或被标记拆除就补一次（每帧只检查两个平时为空的查询，见 UpdatePlaced）。
// 相关：SceneryPloppableUISystem.cs、Systems/GrowableVariantSystem.cs、ssp-ui/src/mods/ssp-panel.tsx。

using System;
using System.Diagnostics;
using System.Text;
using Colossal.UI.Binding;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Game.UI.InGame;
using StaticSceneryPloppables.Systems;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using UnityEngine;
using Building = Game.Buildings.Building;

namespace StaticSceneryPloppables
{
    public partial class SceneryPloppableUISystem
    {
        /// <summary>定位时如果当前镜头比这远（米），就拉近到这个距离，否则建筑太小看不清。</summary>
        private const float LocateZoomMax = 150f;

        /// <summary>「每种建筑已放置多少」的重新统计间隔（Find It 同款：每个统计都要遍历全部已放置的建筑）。</summary>
        private static readonly TimeSpan PlacedScanInterval = TimeSpan.FromMinutes(1);

        /// <summary>「刚有建筑被放下或拆除」触发的补扫之间的最短间隔：被标记拆除的实体会连续几帧留在查询里，不节流就会连扫好几帧。</summary>
        private static readonly TimeSpan PlacedRescanMinInterval = TimeSpan.FromMilliseconds(250);

        private EntityQuery m_PlacedQuery;              // 所有带 prefab 引用的建筑（不含待删除、临时的）
        private EntityQuery m_CreatedQuery;             // 这一帧刚创建的建筑（带 Created 标记，下一帧标记就被拿掉）
        private EntityQuery m_DeletedQuery;             // 已被标记拆除、还没从世界里移除的建筑
        private PrefabSystem m_PrefabSystem;
        private CameraUpdateSystem m_CameraUpdateSystem;
        private GetterValueBinding<string> m_PlacedBinding;
        private string m_PlacedJson = "[]";             // [[目录下标, 已放置数量], …]，只含有已放置的条目
        private bool m_PlacedDirty = true;              // 需要重新统计
        private readonly Stopwatch m_PlacedScanAge = new Stopwatch();
        private int m_LastLocateIndex = -1;             // 上次定位的目录下标和实体：同一条目连续点击时从它的下一个继续
        private Entity m_LastLocatedEntity;

        /// <summary>由主文件的 OnCreate 调用。</summary>
        private void InitLocate()
        {
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_CameraUpdateSystem = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_PlacedQuery = World.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            m_CreatedQuery = World.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Created>(), ComponentType.Exclude<Temp>());
            m_DeletedQuery = World.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Deleted>(), ComponentType.Exclude<Temp>());
            m_PlacedBinding = new GetterValueBinding<string>("ssp", "placed", () => m_PlacedJson);
            AddBinding(m_PlacedBinding);
            AddBinding(new TriggerBinding<int>("ssp", "locate", Locate));
        }

        /// <summary>
        /// 由主文件的 OnUpdate 调用：决定要不要重新统计「每种建筑已放置了多少」。
        /// 面板关着时不统计也不计时，下次打开按「刚打开」处理。
        /// </summary>
        private void UpdatePlaced()
        {
            if (!m_PanelVisible || !GrowableVariantSystem.BuildComplete)
            {
                m_PlacedScanAge.Reset();
                return;
            }

            // 面板开着时，一旦有建筑被放下或被标记拆除，就安排一次补扫——定位按钮才会马上出现 / 消失。
            // 不能只在「退出放置」时补扫：放下一栋之后放置状态还在（可以连着放），拆除也不经过本模组的放置工具。
            // 这两个查询平时是空的，每帧只问一句「是不是空的」，几乎不花时间；真正遍历全部建筑的统计只在下面统一做
            if (!m_CreatedQuery.IsEmptyIgnoreFilter || !m_DeletedQuery.IsEmptyIgnoreFilter)
            {
                m_PlacedDirty = true;
            }

            bool expired = m_PlacedScanAge.IsRunning && m_PlacedScanAge.Elapsed >= PlacedScanInterval;
            if (!m_PlacedDirty && !expired)
            {
                return;
            }

            // 变化触发的补扫要节流；每分钟到期的整点扫描不受这个限制
            if (!expired && m_PlacedScanAge.IsRunning && m_PlacedScanAge.Elapsed < PlacedRescanMinInterval)
            {
                return;
            }

            m_PlacedDirty = false;
            m_PlacedScanAge.Restart();
            ScanPlaced();
        }

        /// <summary>遍历全部已放置的建筑，统计目录里每种建筑各有多少，并推给界面。</summary>
        private void ScanPlaced()
        {
            var catalog = GrowableVariantSystem.Catalog;
            var sw = Stopwatch.StartNew();
            int scanned = 0;   // 日志用：这次遍历了多少栋已放置的建筑

            using (var prefabToIndex = new NativeParallelHashMap<int, int>(catalog.Count, Allocator.TempJob))
            {
                // C# 不允许给 using 变量的成员赋值，这里取一份副本往里写：两者共用同一块底层数据
                var map = prefabToIndex;
                for (int i = 0; i < catalog.Count; i++)
                {
                    if (catalog[i].Building != null && m_PrefabSystem.TryGetEntity(catalog[i].Building, out var prefabEntity))
                    {
                        map[prefabEntity.Index] = i;
                    }
                }

                using (var prefabRefs = m_PlacedQuery.ToComponentDataArray<PrefabRef>(Allocator.TempJob))
                using (var counts = new NativeArray<int>(catalog.Count, Allocator.TempJob))
                {
                    new CountPlacedJob { PrefabRefs = prefabRefs, PrefabToIndex = prefabToIndex, Counts = counts }.Run();

                    var sb = new StringBuilder(8 * 1024);
                    sb.Append('[');
                    for (int i = 0; i < counts.Length; i++)
                    {
                        if (counts[i] <= 0)
                        {
                            continue;
                        }

                        if (sb.Length > 1)
                        {
                            sb.Append(',');
                        }

                        sb.Append('[').Append(i).Append(',').Append(counts[i]).Append(']');
                    }

                    sb.Append(']');
                    m_PlacedJson = sb.ToString();
                    scanned = prefabRefs.Length;
                    // 绑定内部会比较新旧值，内容没变时不会真的推送
                    m_PlacedBinding.Update();
                }
            }

            // 耗时写进日志：这个统计每分钟一次，若在大城市里明显变慢，要改成分帧扫描
            Mod.log.Info($"[SSP] placed scan: {scanned} placed buildings, {catalog.Count} entries, {sw.Elapsed.TotalMilliseconds:F1}ms");
        }

        /// <summary>响应界面的「定位」：把镜头和选中切到这种建筑的下一个已放置实例。</summary>
        private void Locate(int index)
        {
            var catalog = GrowableVariantSystem.Catalog;
            if (index < 0 || index >= catalog.Count || catalog[index].Building == null
                || !m_PrefabSystem.TryGetEntity(catalog[index].Building, out var prefabEntity))
            {
                return;
            }

            // 正在放置时先退出放置（面板保持打开）：否则选中的建筑会和放置工具抢状态
            if (m_Tool != null && m_Tool.IsPlacementActive)
            {
                m_SuppressClosePanel = true;
                m_Tool.DeactivateTool();
            }

            // 同一条目连续点击：从上次定位的那栋的下一个继续；换了条目：从第一栋开始
            Entity previous = m_LastLocateIndex == index ? m_LastLocatedEntity : Entity.Null;
            Entity entity;
            using (var prefabRefs = m_PlacedQuery.ToComponentDataArray<PrefabRef>(Allocator.TempJob))
            using (var entities = m_PlacedQuery.ToEntityArray(Allocator.TempJob))
            using (var result = new NativeReference<Entity>(Allocator.TempJob))
            {
                new NextPlacedJob
                {
                    PrefabRefs = prefabRefs,
                    Entities = entities,
                    PrefabIndex = prefabEntity.Index,
                    Previous = previous,
                    Result = result,
                }.Run();
                entity = result.Value;
            }

            if (entity == Entity.Null)
            {
                // 统计已经过时：这种建筑一栋都不剩了。安排重新统计，把界面上的按钮收掉
                m_PlacedDirty = true;
                return;
            }

            m_LastLocateIndex = index;
            m_LastLocatedEntity = entity;

            var selectedInfo = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            selectedInfo.Focus(entity);          // 镜头：切到原版的跟随相机，平滑飞过去
            selectedInfo.SetSelection(entity);   // 选中：信息面板显示这栋建筑（含本模组的信息卡）
            var orbit = m_CameraUpdateSystem.orbitCameraController;
            if (orbit != null)
            {
                orbit.zoom = Mathf.Min(orbit.zoom, LocateZoomMax);   // 当前太远就拉近，已经很近则保持
            }

            Mod.log.Info($"[SSP] locate: entry {index} -> building {entity.Index}");
        }

        [BurstCompile]
        private struct CountPlacedJob : IJob
        {
            [ReadOnly] public NativeArray<PrefabRef> PrefabRefs;
            [ReadOnly] public NativeParallelHashMap<int, int> PrefabToIndex;
            public NativeArray<int> Counts;

            public void Execute()
            {
                for (int i = 0; i < PrefabRefs.Length; i++)
                {
                    if (PrefabToIndex.TryGetValue(PrefabRefs[i].m_Prefab.Index, out int index))
                    {
                        Counts[index]++;
                    }
                }
            }
        }

        [BurstCompile]
        private struct NextPlacedJob : IJob
        {
            [ReadOnly] public NativeArray<PrefabRef> PrefabRefs;
            [ReadOnly] public NativeArray<Entity> Entities;
            public int PrefabIndex;
            public Entity Previous;
            public NativeReference<Entity> Result;

            public void Execute()
            {
                Entity first = Entity.Null;
                Entity next = Entity.Null;

                // 查询结果的顺序会随实体在块之间移动而变化，所以按实体下标排：下标越小越早放置
                for (int i = 0; i < PrefabRefs.Length; i++)
                {
                    if (PrefabRefs[i].m_Prefab.Index != PrefabIndex)
                    {
                        continue;
                    }

                    Entity entity = Entities[i];
                    if (first == Entity.Null || entity.Index < first.Index)
                    {
                        first = entity;
                    }

                    if (Previous != Entity.Null && entity.Index > Previous.Index
                        && (next == Entity.Null || entity.Index < next.Index))
                    {
                        next = entity;
                    }
                }

                Result.Value = next == Entity.Null ? first : next;   // 到尾了就回到第一栋
            }
        }
    }
}
